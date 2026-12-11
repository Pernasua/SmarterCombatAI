using System;
using System.Collections.Generic;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.CombatExtended;
using SmarterCombatAI.Control;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The Attack part of the action mask (rwsim env/mask.cpp build_action_mask, attack_legal): for each
    /// target slot (an enemy row, a structure row, a cell target row, as the schema's
    /// attack_target_slots order them) and each verb slot ("primary", "melee"), whether the game would
    /// carry the attack out now. Awareness and legality are separate: an enemy behind a wall has its row,
    /// and its ranged option stays masked.
    /// </summary>
    public static class AttackMask
    {
        public static void Fill(DecisionContext context, Targets targets, ObservationFrame frame)
        {
            ActionLayout layout = frame.Schema.Actions;
            int verbs = layout.VerbSlots.Count;
            byte[] mask = frame.ActionMask;
            IReadOnlyList<TargetSlotRange> ranges = layout.AttackTargetSlots;
            for (int r = 0; r < ranges.Count; r++)
            {
                TargetSlotRange range = ranges[r];
                int rows = RowsOf(range.Family, context, targets);
                for (int row = 0; row < rows && row < range.Rows; row++)
                {
                    LocalTargetInfo target = TargetOf(range.Family, row, context, targets);
                    for (int v = 0; v < verbs; v++)
                    {
                        string name = layout.VerbSlots[v];
                        bool legal = Legal(context, target, context.SlotNamed(name), CeAimModes.OfSlot(name));
                        mask[layout.AttackOffset + (range.FirstSlot + row) * verbs + v] = legal ? (byte)1 : (byte)0;
                    }
                }
            }
        }

        /// <summary>Whether the frame's mask allows an attack on a family's row with a named verb slot.</summary>
        public static bool Allows(ObservationFrame frame, string family, int row, string verbSlot)
        {
            ActionLayout layout = frame.Schema.Actions;
            int verbs = layout.VerbSlots.Count;
            int v = 0;
            while (v < verbs && layout.VerbSlots[v] != verbSlot)
            {
                v++;
            }

            if (v == verbs)
            {
                return false;
            }

            IReadOnlyList<TargetSlotRange> ranges = layout.AttackTargetSlots;
            for (int r = 0; r < ranges.Count; r++)
            {
                TargetSlotRange range = ranges[r];
                if (range.Family == family && row < range.Rows)
                {
                    return frame.ActionMask[layout.AttackOffset + (range.FirstSlot + row) * verbs + v] != 0;
                }
            }

            return false;
        }

        internal static bool AllowsPrimary(ObservationFrame frame, string family, int row) =>
            Allows(frame, family, row, "primary") || Allows(frame, family, row, "aimed_shot")
                || Allows(frame, family, row, "snapshot") || Allows(frame, family, row, "suppress_fire");

        /// <summary>
        /// rwsim attack_legal: the env's target rules (a pawn that may act and is not stunned; a spawned
        /// target other than itself that is a standing threat, or a destroyable structure that is not
        /// friendly; a cell only for a verb that targets cells; for melee a thing inside the allowed
        /// area), a pawn capable of violence (Pawn.TryStartAttack), then the verb's: melee needs a thing
        /// the pawn can reach to touch (the travel flood touches it, else Reachability.CanReach); a ranged
        /// verb Verb.Available and Verb.CanHitTargetFrom the pawn's cell. A busy stance masks nothing.
        /// </summary>
        public static bool Legal(DecisionContext context, LocalTargetInfo target, VerbSlot slot, CeAimMode mode = CeAimMode.None)
        {
            if (!slot.Present || !TargetAllowed(context, target, slot.Melee))
            {
                return false;
            }

            Pawn pawn = context.Pawn;
            if (pawn.WorkTagIsDisabled(WorkTags.Violent) || (!target.HasThing && !slot.CanTargetLocations))
            {
                return false;
            }

            if (slot.Melee)
            {
                if (FloodTouches(context, target.Thing))
                {
                    return true;
                }

                TraverseParms parms = TraverseParms.For(pawn, Danger.Deadly, TraverseMode.ByPawn, canBashDoors: false);
                return context.Map.reachability.CanReach(pawn.Position, target, PathEndMode.Touch, parms);
            }

            if (mode == CeAimMode.None)
            {
                return slot.Verb.Available() && slot.Verb.CanHitTargetFrom(pawn.Position, target);
            }

            if (target.HasThing && !(target.Thing is Pawn) && target.Thing.def.Fillage == FillCategory.None
                && !CeAttacks.CanDamageZeroFill(slot.Verb))
            {
                return false;
            }

            return CeAttacks.CanHit(slot.Verb, mode, pawn.Position, target);
        }

        private static bool TargetAllowed(DecisionContext context, LocalTargetInfo target, bool melee)
        {
            Pawn pawn = context.Pawn;
            if (!context.CanAct || pawn.stances.stunner.Stunned || !target.IsValid)
            {
                return false;
            }

            Thing thing = target.Thing;
            if (thing != null)
            {
                if (!thing.Spawned || thing.Destroyed || thing == pawn)
                {
                    return false;
                }

                if (thing is Pawn victim)
                {
                    if (victim.Downed || victim.ThreatDisabled(pawn))
                    {
                        return false;
                    }
                }
                else if (!thing.def.destroyable || !thing.def.useHitPoints
                    || (!melee && CoverUtility.ThingCovered(thing, context.Map))
                    || (thing is Building building && PowerTargets.IsUntargetableInfrastructure(building))
                    || Targets.RelationOf(context, thing) == StructureRelation.Friendly)
                {
                    return false;
                }
            }
            else if (melee)
            {
                return false;
            }

            return !melee || !BrainControl.TryGetAllowedArea(pawn, out IntVec3 center, out float radius) || target.Cell.InHorDistOf(center, radius);
        }

        // rwsim flood_touches: a cell the travel flood reached touches the thing (one of its cells or a
        // cardinal neighbour of one).
        private static bool FloodTouches(DecisionContext context, Thing thing)
        {
            CellRect rect = thing.OccupiedRect();
            for (int x = rect.minX; x <= rect.maxX; x++)
            {
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    var cell = new IntVec3(x, 0, z);
                    if (context.TravelTicks(cell) >= 0 || context.TravelTicks(cell + IntVec3.North) >= 0 || context.TravelTicks(cell + IntVec3.South) >= 0
                        || context.TravelTicks(cell + IntVec3.East) >= 0 || context.TravelTicks(cell + IntVec3.West) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int RowsOf(string family, DecisionContext context, Targets targets)
        {
            switch (family)
            {
                case "enemy": return context.Enemies.Count;
                case "structure": return targets.StructureRows;
                case "cell_target": return targets.Cells.Count;
                default: throw new NotSupportedException("no attack targets in family " + family);
            }
        }

        private static LocalTargetInfo TargetOf(string family, int row, DecisionContext context, Targets targets)
        {
            switch (family)
            {
                case "enemy": return context.Enemies[row];
                case "structure": return targets.Structures[row].Thing;
                default: return targets.Cells[row].Cell;
            }
        }
    }
}

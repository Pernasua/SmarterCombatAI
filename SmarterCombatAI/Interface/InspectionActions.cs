using System.Collections.Generic;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Control;
using SmarterCombatAI.Observation;
using Verse;

namespace SmarterCombatAI.Interface
{
    /// <summary>Player-readable actions resolved from one observation's legal mask.</summary>
    internal sealed class InspectionActions
    {
        public List<ActionRow> Attacks { get; } = new List<ActionRow>();
        public List<ActionRow> Moves { get; } = new List<ActionRow>();
        public List<ActionRow> Abilities { get; } = new List<ActionRow>();
        public bool CanContinue { get; private set; }
        public bool CanWait { get; private set; }

        public void Clear()
        {
            Attacks.Clear();
            Moves.Clear();
            Abilities.Clear();
            CanContinue = false;
            CanWait = false;
        }

        public void Read(ObservationFrame frame)
        {
            ActionLayout layout = frame.Schema.Actions;
            byte[] mask = frame.Buffers.ActionMask;
            CanContinue = Allows(layout, mask, ActionKind.Continue);
            CanWait = Allows(layout, mask, ActionKind.Idle);
            ReadOptions(frame, ActionKind.Attack, layout.AttackOffset, layout.AttackSize, Attacks);
            ReadOptions(frame, ActionKind.Move, layout.MoveOffset, layout.MoveSize, Moves);

            if (!layout.HasAbilities || !Allows(layout, mask, ActionKind.UseAbility))
            {
                return;
            }

            for (int row = 0; row < layout.AbilitySize; row++)
            {
                if (mask[layout.AbilityOffset + row] != 0 && frame.TryGetUsable(row, out BrainUsable usable))
                {
                    ReadAbility(frame, row, usable);
                }
            }
        }

        private static void ReadOptions(ObservationFrame frame, ActionKind kind, int offset, int count, List<ActionRow> rows)
        {
            ActionLayout layout = frame.Schema.Actions;
            byte[] mask = frame.Buffers.ActionMask;
            if (!Allows(layout, mask, kind))
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (mask[offset + i] != 0 && ActionResolver.TryResolve(new PolicyAction(kind, i), frame, out BrainDecision decision, out _))
                {
                    LocalTargetInfo target = kind == ActionKind.Move ? new LocalTargetInfo(decision.Cell) : decision.Target;
                    rows.Add(new ActionRow(Describe(decision, frame.Pawn), target));
                }
            }
        }

        private void ReadAbility(ObservationFrame frame, int row, BrainUsable usable)
        {
            ActionLayout layout = frame.Schema.Actions;
            byte[] mask = frame.Buffers.ActionMask;
            var destinations = new List<string>();
            int destinationOffset = layout.AbilityTarget2Offset + row * layout.AbilityTarget2Size;
            for (int i = 0; i < layout.AbilityTarget2Size; i++)
            {
                if (mask[destinationOffset + i] != 0 && ActionSlots.TryUseDestination(layout, i, out SlotRef slot))
                {
                    destinations.Add(TargetLabel(frame.Target(slot.Family, slot.Row), frame.Pawn));
                }
            }

            string verb = UsableLabel(usable);
            string detail = destinations.Count == 0 ? null : "Destinations\n" + string.Join(", ", destinations);
            int targetOffset = layout.AbilityTarget1Offset + row * layout.AbilityTarget1Size;
            for (int i = 0; i < layout.AbilityTarget1Size; i++)
            {
                if (mask[targetOffset + i] == 0 || !ActionSlots.TryUseTarget(layout, i, out SlotRef slot))
                {
                    continue;
                }

                LocalTargetInfo target = frame.Target(slot.Family, slot.Row);
                string label = verb + " · " + TargetLabel(target, frame.Pawn);
                if (destinations.Count > 0)
                {
                    label += " (" + destinations.Count + (destinations.Count == 1 ? " destination)" : " destinations)");
                }

                Abilities.Add(new ActionRow(label, target, detail));
            }
        }

        private static bool Allows(ActionLayout layout, byte[] mask, ActionKind kind)
        {
            return mask[ActionKinds.MaskIndex(layout, kind)] != 0;
        }

        public static string Describe(BrainDecision decision, Pawn pawn)
        {
            switch (decision.Kind)
            {
                case ActionKind.Continue: return "Continue";
                case ActionKind.Idle: return "Wait";
                case ActionKind.Move: return "Move to " + TargetLabel(decision.Cell, pawn);
                case ActionKind.Attack:
                    string weapon = decision.Verb?.verbProps.IsMeleeAttack == true ? "melee"
                        : decision.Verb?.EquipmentSource?.LabelShort ?? "ranged";
                    return "Attack " + TargetLabel(decision.Target, pawn) + " · " + weapon;
                case ActionKind.UseAbility:
                    string label = UsableLabel(decision.Usable) + " · " + TargetLabel(decision.Target, pawn);
                    return decision.Destination.IsValid ? label + " to " + TargetLabel(decision.Destination, pawn) : label;
                default: return decision.Kind.ToString();
            }
        }

        public static bool IsVisible(LocalTargetInfo target, Map map)
        {
            return target.IsValid && map != null && target.Cell.InBounds(map) && !target.Cell.Fogged(map)
                && (!target.HasThing || target.Thing.Spawned && target.Thing.Map == map);
        }

        private static string TargetLabel(LocalTargetInfo target, Pawn pawn)
        {
            if (target.Thing == pawn)
            {
                return "Self";
            }

            if (!IsVisible(target, pawn.Map))
            {
                return "Unseen target";
            }

            return target.HasThing ? target.Thing.LabelShortCap.ToString() : "(" + target.Cell.x + ", " + target.Cell.z + ")";
        }

        private static string UsableLabel(BrainUsable usable)
        {
            switch (usable.Kind)
            {
                case UsableKind.Ability: return usable.Ability?.def?.LabelCap.ToString() ?? "Use ability";
                case UsableKind.Pack: return "Use " + (usable.Verb?.EquipmentSource?.LabelShort ?? "pack");
                case UsableKind.Drug: return "Take " + (usable.Drug?.label ?? "drug");
                case UsableKind.SwitchAmmo: return "Switch ammo";
                case UsableKind.FieldTend: return "Field tend";
                case UsableKind.BeatFire: return "Beat out fire";
                case UsableKind.SwitchWeapon: return "Equip " + (usable.Weapon?.LabelShort ?? "weapon");
                case UsableKind.Pickup: return "Pick up weapon";
                case UsableKind.PickupToInventory: return "Pick up to inventory";
                case UsableKind.ManTurret: return "Man turret";
                case UsableKind.TargetTurret: return "Target turret";
                case UsableKind.WearApparel: return "Wear apparel";
                case UsableKind.UseOutfitStand: return "Swap outfit";
                default: return usable.Kind.ToString();
            }
        }

        internal readonly struct ActionRow
        {
            public ActionRow(string label, LocalTargetInfo target, string detail = null)
            {
                Label = label;
                Target = target;
                Detail = detail;
                Tooltip = label + "\nClick to center the camera." + (detail == null ? "" : "\n" + detail);
            }

            public string Label { get; }
            public LocalTargetInfo Target { get; }
            public string Detail { get; }
            public string Tooltip { get; }
        }
    }
}

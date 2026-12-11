using System;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.CombatExtended;
using SmarterCombatAI.Control;
using Verse;

namespace SmarterCombatAI.Interface
{
    internal static class TacticalLabels
    {
        internal static string Intent(Pawn pawn, BrainPawnState state, TacticalControl control, int now, out string equipment)
        {
            equipment = null;
            if (control == TacticalControl.Downed)
                return "Unable to fight";
            if (control == TacticalControl.Idle)
                return "Waiting for contact";
            if (CeAmmo.Reloading(pawn))
            {
                string ammo = CeAmmo.SelectedAmmo(pawn)?.label;
                return ammo == null ? "Reloading" : "Reloading " + ammo;
            }
            if (control != TacticalControl.Active)
                return pawn.CurJob?.GetReport(pawn).CapitalizeFirst() ?? "Holding position";

            if (state.RecentUseTick >= 0 && now - state.RecentUseTick < 58 && state.RecentUseTick >= state.Intent.ChangedTick)
                return Option(state.RecentUse, pawn, true);
            if (state.IntentFailed || state.Intent.Kind == IntentKind.Idle)
                return "Holding position";

            switch (state.Intent.Kind)
            {
                case IntentKind.Move: return Option(BrainDecision.Move(state.Intent.Target.Cell), pawn, true);
                case IntentKind.Attack:
                    equipment = state.Intent.Verb?.EquipmentSource?.LabelShort;
                    return Option(BrainDecision.Attack(state.Intent.Target, state.Intent.Verb), pawn, true);
                case IntentKind.ManTurret: return "Manning " + (state.Intent.Target.HasThing ? state.Intent.Target.Thing.LabelShort : "emplacement");
                default: return "Watching the battlefield";
            }
        }

        internal static string Option(BrainDecision decision, Pawn pawn, bool inProgress = false)
        {
            switch (decision.Kind)
            {
                case ActionKind.Continue:
                    return "Continue current action";
                case ActionKind.Idle:
                    return "Hold position";
                case ActionKind.Move:
                    string cover = CoverAt(decision.Cell, pawn);
                    return cover == null ? (inProgress ? "Repositioning" : "Reposition in the open")
                        : (inProgress ? "Moving to " : "Reposition to ") + cover;
                case ActionKind.Attack:
                    Thing weapon = decision.Verb?.EquipmentSource;
                    string attack = inProgress ? "Engaging " : decision.Verb?.verbProps.IsMeleeAttack == true ? "Strike "
                        : weapon?.def.defName.StartsWith("Weapon_Grenade", StringComparison.Ordinal) == true ? "Throw at " : "Shoot ";
                    return attack + Target(decision.Target, pawn);
                case ActionKind.UseAbility:
                    return Use(decision, pawn, inProgress);
                default:
                    return "Assessing the situation";
            }
        }

        private static string Use(BrainDecision decision, Pawn pawn, bool inProgress)
        {
            BrainUsable usable = decision.Usable;
            switch (usable.Kind)
            {
                case UsableKind.Reload:
                    return inProgress ? "Reloading" : "Reload";
                case UsableKind.SwitchAmmo:
                    return (inProgress ? "Loading " : "Load ") + (usable.Ammo?.label ?? "different ammunition");
                case UsableKind.Ability:
                    string cast = (inProgress ? "Casting " : "Cast ") + (usable.Ability?.def?.label ?? "ability");
                    if (decision.Destination.IsValid)
                        return cast + " → " + (CoverAt(decision.Destination.Cell, pawn) ?? "new position");
                    return decision.Target.Thing == pawn ? cast : cast + " at " + Target(decision.Target, pawn);
                case UsableKind.Pack:
                    return (inProgress ? "Using " : "Use ") + (usable.Verb?.EquipmentSource?.LabelShort ?? "utility pack");
                case UsableKind.Drug:
                    return (inProgress ? "Taking " : "Take ") + (usable.Drug?.label ?? "combat drug");
                case UsableKind.FieldTend:
                    return (inProgress ? "Tending " : "Tend ") + Target(decision.Target, pawn);
                case UsableKind.BeatFire:
                    return (inProgress ? "Putting out fire on " : "Put out fire on ") + Target(decision.Target, pawn);
                case UsableKind.Carry:
                    return (inProgress ? "Carrying " : "Carry ") + Target(decision.Target, pawn);
                case UsableKind.SwitchWeapon:
                    return (inProgress ? "Equipping " : "Equip ") + (usable.Weapon?.LabelShort ?? "weapon");
                case UsableKind.ManTurret:
                    return (inProgress ? "Manning " : "Man ") + Target(decision.Target, pawn);
                case UsableKind.TargetTurret:
                    return (inProgress ? "Directing fire at " : "Direct fire at ") + Target(decision.Target, pawn);
                case UsableKind.WearApparel:
                    return (inProgress ? "Suiting up at " : "Suit up at ") + Target(decision.Target, pawn);
                case UsableKind.UseOutfitStand:
                    return (inProgress ? "Swapping outfits at " : "Swap outfits at ") + Target(decision.Target, pawn);
                default:
                    return inProgress ? "Picking up a weapon" : "Pick up a weapon";
            }
        }

        private static string Target(LocalTargetInfo target, Pawn pawn)
        {
            if (!InspectionActions.IsVisible(target, pawn.MapHeld))
                return "an unseen target";
            return target.HasThing ? target.Thing.LabelShort : CoverAt(target.Cell, pawn) ?? "the target position";
        }

        private static string CoverAt(IntVec3 cell, Pawn pawn)
        {
            Map map = pawn.MapHeld;
            if (map == null || !cell.InBounds(map) || cell.Fogged(map))
                return null;

            Thing strongest = null;
            float score = 0f;
            foreach (IntVec3 direction in GenAdj.CardinalDirections)
            {
                IntVec3 next = cell + direction;
                if (!next.InBounds(map) || next.Fogged(map))
                    continue;
                Thing cover = next.GetCover(map);
                float coverScore = cover?.BaseBlockChance() ?? 0f;
                if (coverScore > score)
                {
                    strongest = cover;
                    score = coverScore;
                }
            }
            return strongest?.def.label;
        }
    }
}

using System;
using System.Collections;
using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal static class CeAttacks
    {
        private static readonly Type FireModes = CeAccess.TypeNamed("CompFireModes");
        private static readonly Type AimModeType = CeAccess.TypeNamed("AimMode");
        private static readonly Type LaunchVerb = CeAccess.TypeNamed("Verb_LaunchProjectileCE");

        /// <summary>CE's projectile verb is in the game: its combat code is loaded, whatever the mod list calls it.</summary>
        internal static bool CodeLoaded => LaunchVerb != null;

        internal static bool Available => LaunchVerb != null && FireModes != null && AimModeType != null;

        internal static bool IsRanged(Verb verb) => verb != null && LaunchVerb != null && LaunchVerb.IsInstanceOfType(verb);

        internal static ThingComp Modes(Verb verb) => CeAccess.Comp(verb?.EquipmentSource, FireModes);

        internal static object GameMode(Verb verb, CeAimMode mode)
        {
            if (mode == CeAimMode.None || !IsRanged(verb))
            {
                return null;
            }

            ThingComp modes = Modes(verb);
            if (modes == null && mode == CeAimMode.Snapshot && AimModeType != null)
            {
                return Enum.Parse(AimModeType, nameof(CeAimMode.Snapshot));
            }

            if (CeAccess.Read<IEnumerable>(modes, "AvailableAimModes") is IEnumerable available)
            {
                foreach (object choice in available)
                {
                    if (choice.ToString() == mode.ToString())
                    {
                        return choice;
                    }
                }
            }

            return null;
        }

        internal static bool CanHit(Verb verb, CeAimMode mode, IntVec3 origin, LocalTargetInfo target)
        {
            if (!CeAmmo.CanFire(verb)) return false;
            ThingComp modes = Modes(verb);
            object current = CeAccess.Read<object>(modes, "CurrentAimMode");
            object requested = GameMode(verb, mode);
            if (requested == null)
            {
                return false;
            }

            try
            {
                CeAccess.Set(modes, "CurrentAimMode", requested);
                return verb.Available() && verb.CanHitTargetFrom(origin, target);
            }
            finally
            {
                CeAccess.Set(modes, "CurrentAimMode", current);
            }
        }

        internal static bool ApplyMode(Verb verb, CeAimMode mode) =>
            mode == CeAimMode.None || GameMode(verb, mode) is object selection
                && (Modes(verb) == null || CeAccess.Set(Modes(verb), "CurrentAimMode", selection));

        /// <summary>
        /// rwsim ce_ranged_can_damage_zero_fill: Combat Extended's flight checks skip non-pawn
        /// FillCategory.None buildings (such as exposed PowerConduit), so only explosive or
        /// fragmenting projectiles can damage them at range.
        /// </summary>
        internal static bool CanDamageZeroFill(Verb verb)
        {
            ThingDef projectile = CeRead.Projectile(verb);
            if (projectile?.projectile == null)
            {
                return false;
            }

            if (projectile.projectile.explosionRadius > 0f)
            {
                return true;
            }

            if (projectile.comps != null)
            {
                for (int i = 0; i < projectile.comps.Count; i++)
                {
                    string typeName = projectile.comps[i]?.GetType().Name;
                    if (typeName == "CompProperties_ExplosiveCE" || typeName == "CompProperties_Fragments")
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}

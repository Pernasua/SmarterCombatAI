using CombatExtended;
using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        private static CompFireModes Modes(Verb verb) => verb?.EquipmentSource?.TryGetComp<CompFireModes>();

        private static AimMode? GameMode(Verb verb, CeAimMode mode)
        {
            if (verb is not Verb_LaunchProjectileCE) return null;

            AimMode requested;
            switch (mode)
            {
                case CeAimMode.AimedShot: requested = AimMode.AimedShot; break;
                case CeAimMode.SuppressFire: requested = AimMode.SuppressFire; break;
                case CeAimMode.Snapshot: requested = AimMode.Snapshot; break;
                default: return null;
            }

            var modes = Modes(verb);
            if (modes == null) return mode == CeAimMode.Snapshot ? AimMode.Snapshot : null;
            return modes.AvailableAimModes.Contains(requested) ? requested : null;
        }

        public bool SupportsMode(Verb verb, CeAimMode mode) => GameMode(verb, mode).HasValue;

        public bool CanFire(Verb verb) => verb.EquipmentSource?.TryGetComp<CompAmmoUser>()?.CanBeFiredNow ?? true;

        public bool CanHit(Verb verb, CeAimMode mode, IntVec3 origin, LocalTargetInfo target)
        {
            // CE can start a reload in Available(). Building an observation must not issue orders.
            if (!CanFire(verb) || GameMode(verb, mode) is not AimMode requested) return false;

            var modes = Modes(verb);
            if (modes == null) return verb.Available() && verb.CanHitTargetFrom(origin, target);

            AimMode current = modes.CurrentAimMode;
            try
            {
                modes.CurrentAimMode = requested;
                return verb.Available() && verb.CanHitTargetFrom(origin, target);
            }
            finally
            {
                modes.CurrentAimMode = current;
            }
        }

        public bool ApplyMode(Verb verb, CeAimMode mode)
        {
            if (mode == CeAimMode.None) return true;
            if (GameMode(verb, mode) is not AimMode selection) return false;

            var modes = Modes(verb);
            if (modes != null) modes.CurrentAimMode = selection;
            return true;
        }

        public bool CanDamageZeroFill(Verb verb)
        {
            ThingDef projectile = Projectile(verb);
            if (projectile?.projectile == null) return false;
            return projectile.projectile.explosionRadius > 0f ||
                projectile.comps?.Exists(comp => comp is CompProperties_ExplosiveCE or CompProperties_Fragments) == true;
        }
    }
}

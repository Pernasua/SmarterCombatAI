using RimWorld;
using SmarterCombatAI.Brain.Observation;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Schema v4's weapon fields (rwsim env/usable.cpp describe_weapon and weapon_at): a weapon by
    /// its own def and stats, before any wielder's.
    /// </summary>
    public static class WeaponDescriptions
    {
        private static StatDef meleeArmorPenetration;

        /// <summary>A weapon order's weapon: an item with CompEquippable (ThingDef.IsWeapon and TryGetComp&lt;CompEquippable&gt;).</summary>
        public static bool IsOrderWeapon(Thing thing) => thing.def.IsWeapon && thing.TryGetComp<CompEquippable>() != null;

        /// <summary>The weapon a pick-up at the cell takes: the first order weapon among the cell's things, else null.</summary>
        public static Thing WeaponAt(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map))
            {
                return null;
            }

            foreach (Thing thing in cell.GetThingList(map))
            {
                if (IsOrderWeapon(thing))
                {
                    return thing;
                }
            }

            return null;
        }

        /// <summary>
        /// Whether the weapon is ranged (ThingDef.IsRangedWeapon), its primary verb's range, and its
        /// damage per second and armor penetration: a gun's projectile's for the weapon
        /// (ProjectileProperties.GetDamageAmount and GetArmorPenetration) times its burst, over the
        /// verb's warmup, the weapon's RangedWeapon_Cooldown and the burst's intervals; a melee
        /// weapon's MeleeWeapon_AverageDPS and MeleeWeapon_AverageArmorPenetration, which read no
        /// wielder for a weapon nobody holds or wears.
        /// </summary>
        public static WeaponValues Describe(Thing weapon)
        {
            var values = new WeaponValues { Present = true };
            ThingDef def = weapon.def;
            if (!def.IsRangedWeapon)
            {
                values.Dps = weapon.GetStatValue(StatDefOf.MeleeWeapon_AverageDPS);
                if (meleeArmorPenetration == null)
                {
                    meleeArmorPenetration = DefDatabase<StatDef>.GetNamed("MeleeWeapon_AverageArmorPenetration");
                }

                values.ArmorPenetration = weapon.GetStatValue(meleeArmorPenetration);
                return values;
            }

            values.Ranged = true;
            VerbProperties verb = null;
            foreach (VerbProperties candidate in def.Verbs)
            {
                if (candidate.isPrimary)
                {
                    verb = candidate;
                    break;
                }
            }

            if (verb == null)
            {
                return values;
            }

            values.Range = verb.range;
            ThingDef projectile = verb.defaultProjectile;
            if (projectile?.projectile == null || projectile.projectile.damageDef == null)
            {
                return values;
            }

            float perShot = projectile.projectile.GetDamageAmount(weapon);
            values.ArmorPenetration = projectile.projectile.GetArmorPenetration(weapon);
            int burst = Mathf.Max(verb.burstShotCount, 1);
            int cycle = verb.warmupTime.SecondsToTicks() + weapon.GetStatValue(StatDefOf.RangedWeapon_Cooldown).SecondsToTicks()
                + (burst - 1) * verb.ticksBetweenBurstShots;
            values.Dps = cycle > 0 ? perShot * burst * 60f / cycle : 0f;
            return values;
        }
    }
}

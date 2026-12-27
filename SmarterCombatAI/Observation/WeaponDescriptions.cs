using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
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
        /// <summary>A weapon order's weapon: an item with CompEquippable (ThingDef.IsWeapon and CompEquippable in def.comps).</summary>
        public static bool IsOrderWeapon(Thing thing) => thing != null && MapBuildingCache.IsOrderWeaponDef(thing.def);

        /// <summary>The weapon a pick-up at the cell takes: the first order weapon among the cell's things, else null.</summary>
        public static Thing WeaponAt(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map))
            {
                return null;
            }

            List<Thing> things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (IsOrderWeapon(things[i]))
                {
                    return things[i];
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
                values.ArmorPenetration = weapon.GetStatValue(ScaDefOf.MeleeWeapon_AverageArmorPenetration);
                return values;
            }

            values.Ranged = true;
            Verb verb = weapon.TryGetComp<CompEquippable>()?.PrimaryVerb;
            if (verb == null)
            {
                return values;
            }

            // A weapon on the ground has no caster for EffectiveRange. Apply its own modifier.
            values.Range = verb.verbProps.range * weapon.GetStatValue(StatDefOf.RangedWeapon_RangeMultiplier);
            ThingDef round = verb.GetProjectile() ?? verb.verbProps.defaultProjectile;
            if (round?.projectile?.damageDef == null)
            {
                return values;
            }

            float perShot = round.projectile.GetDamageAmount(weapon);
            values.ArmorPenetration = CeDetector.Api?.WeaponOptionPenetration(round, weapon)
                ?? round.projectile.GetArmorPenetration(weapon);
            int burst = Mathf.Max(verb.BurstShotCount, 1);
            int cycle = verb.WarmupTime.SecondsToTicks() + weapon.GetStatValue(StatDefOf.RangedWeapon_Cooldown).SecondsToTicks()
                + (burst - 1) * verb.TicksBetweenBurstShots;
            values.Dps = cycle > 0 ? perShot * burst * (float)GenTicks.TicksPerRealSecond / cycle : 0f;
            return values;
        }
    }
}

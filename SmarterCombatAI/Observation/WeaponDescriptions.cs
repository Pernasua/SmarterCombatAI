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

        // Held and spare weapons use the same base hit. CE supplies its own penetration values.
        internal static (DamageDef Type, float Damage, float Penetration) RangedHit(Verb verb, Thing weapon, ThingDef round)
        {
            ProjectileProperties projectile = round?.projectile;
            if (projectile?.damageDef != null)
            {
                // Firefoam's damage value measures extinguishing power.
                if (projectile.damageDef.workerClass == typeof(DamageWorker_Extinguish))
                    return default;

                return (projectile.damageDef, projectile.GetDamageAmount(weapon), projectile.GetArmorPenetration(weapon));
            }

            DamageDef damage = verb switch
            {
                Verb_ShootBeam => verb.verbProps.beamDamageDef,
                Verb_SpewFire => DamageDefOf.Flame,
                _ => null
            };
            if (damage == null)
                return default;

            // A fixed total is split over the beam's path. There is no per-cell amount until it fires.
            float amount = verb.verbProps.beamTotalDamage > 0f ? 0f : Mathf.Max(0, damage.defaultDamage);
            return (damage, amount, Mathf.Max(0f, damage.defaultArmorPenetration));
        }

        /// <summary>Compare a weapon's stats before applying a wielder's modifiers.</summary>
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
            var hit = RangedHit(verb, weapon, round);
            if (hit.Type == null)
                return values;

            values.ArmorPenetration = CeDetector.Api?.WeaponOptionPenetration(round, weapon) ?? hit.Penetration;
            int burst = Mathf.Max(verb.BurstShotCount, 1);
            int cycle = verb.WarmupTime.SecondsToTicks() + weapon.GetStatValue(StatDefOf.RangedWeapon_Cooldown).SecondsToTicks()
                + (burst - 1) * verb.TicksBetweenBurstShots;
            values.Dps = cycle > 0 ? hit.Damage * burst * GenTicks.TicksPerRealSecond / cycle : 0f;
            return values;
        }
    }
}

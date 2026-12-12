using System;
using System.Collections.Generic;
using CombatExtended;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter : ICombatExtended
    {
        public CePawnValues PawnState(Pawn pawn, Verb primary, bool self, in ArmorRatings armor)
        {
            var suppressable = pawn.TryGetComp<CompSuppressable>();
            float suppression = suppressable?.CurrentSuppression ?? 0f;
            float threshold = suppressable?.SuppressionThreshold ?? 0f;
            var ammo = Ammo(pawn);
            int size = ammo?.MagSize ?? 0;
            bool reloading = Reloading(pawn);
            var values = new CePawnValues
            {
                Suppression = threshold > 0f ? Mathf.Min(suppression / threshold, 20f) : suppression > 0f ? 20f : 0f,
                Crouching = CE_Utility.IsCrouching(pawn),
                Hunkered = suppressable?.IsHunkering ?? false,
                Magazine = size > 0 ? (float)ammo.CurMagCount / size : 0f,
                Reloading = reloading,
                Sharp = armor.Sharp,
                Blunt = armor.Blunt,
            };
            if (self)
            {
                var inventory = pawn.TryGetComp<CompInventory>();
                float capacity = inventory?.capacityBulk ?? 0f;
                values.Reserve = (float)Reserve(ammo) / Math.Max(size, 1);
                values.Bulk = capacity > 0f ? inventory.currentBulk / capacity : 0f;
                if (reloading && pawn.jobs.curDriver?.CurToilIndex == 0)
                    values.ReloadTicks = Math.Max(0, pawn.jobs.curDriver.ticksLeftThisToil);
                values.Sway = (primary as Verb_LaunchProjectileCE)?.SwayAmplitude ?? 0f;
            }

            return values;
        }

        public ArmorRatings ReadArmor(Pawn pawn, IReadOnlyList<Apparel> worn, CeArmorProfile profile)
        {
            profile.Clear();
            foreach (BodyPartRecord part in pawn.RaceProps.body.AllParts)
            {
                if (part.depth != BodyPartDepth.Outside || (part.coverage < 0.1f
                    && !part.def.tags.Contains(BodyPartTagDefOf.BreathingPathway)
                    && !part.def.tags.Contains(BodyPartTagDefOf.SightSource)))
                {
                    continue;
                }

                float sharp = ArmorUtilityCE.PartialStat(pawn, StatDefOf.ArmorRating_Sharp, part);
                float blunt = ArmorUtilityCE.PartialStat(pawn, StatDefOf.ArmorRating_Blunt, part);
                float heat = ArmorUtilityCE.PartialStat(pawn, StatDefOf.ArmorRating_Heat, part);
                if (worn != null)
                {
                    for (int i = 0; i < worn.Count; i++)
                    {
                        Apparel item = worn[i];
                        sharp += ArmorUtilityCE.PartialStat(item, StatDefOf.ArmorRating_Sharp, part);
                        blunt += ArmorUtilityCE.PartialStat(item, StatDefOf.ArmorRating_Blunt, part);
                        heat += ArmorUtilityCE.PartialStat(item, StatDefOf.ArmorRating_Heat, part);
                    }
                }

                profile.Add(part.coverage, sharp, blunt, heat);
            }

            return new ArmorRatings { Sharp = profile.Sharp, Blunt = profile.Blunt, Heat = profile.Heat };
        }

        private static ThingDef Projectile(Verb verb) =>
            (verb as Verb_LaunchProjectileCE)?.Projectile ?? verb?.verbProps.defaultProjectile;

        private static CePenetration RoundPenetration(ThingDef projectile, Thing weapon)
        {
            if (projectile?.projectile is not ProjectilePropertiesCE props) return default;
            float multiplier = weapon?.GetStatValue(StatDefOf.RangedWeapon_ArmorPenetrationMultiplier) ?? 1f;
            return new CePenetration(props.armorPenetrationSharp * multiplier, props.armorPenetrationBlunt * multiplier);
        }

        public CePenetration Penetration(Verb verb)
        {
            if (verb == null) return default;
            if (verb is Verb_MeleeAttackCE melee)
                return new CePenetration(melee.ArmorPenetrationSharp, melee.ArmorPenetrationBlunt);
            return verb.verbProps.IsMeleeAttack ? default : RoundPenetration(Projectile(verb), verb.EquipmentSource);
        }

        public CeVerbValues VerbState(Pawn pawn, Verb verb)
        {
            var values = new CeVerbValues { Penetration = Penetration(verb), HasAmmoForBurst = true, Pellets = 1 };
            if (verb.verbProps.IsMeleeAttack) return values;
            ThingDef projectile = Projectile(verb);
            var props = projectile?.projectile as ProjectilePropertiesCE;
            int shots = Shots(verb);
            if (props != null)
            {
                values.Pellets = Math.Max(props.pelletCount, 1);
                float amount = props.GetDamageAmount(1f, null) * props.suppressionFactor * props.airborneSuppressionFactor;
                if (props.explosionRadius == 0f && projectile.comps != null)
                {
                    foreach (CompProperties comp in projectile.comps)
                    {
                        if (comp is CompProperties_ExplosiveCE explosive) amount = explosive.damageAmountBase;
                    }
                }

                values.SuppressionPower = Math.Max(0f, amount) * 2f * values.Pellets * shots;
                MarkDamage(props.damageDef, ref values);
                if (props.secondaryDamage != null)
                {
                    foreach (var damage in props.secondaryDamage) MarkDamage(damage.def, ref values);
                }
                values.Shrapnel = projectile.comps?.Exists(comp => comp is CompProperties_Fragments) == true;
            }

            var verbProps = verb.verbProps as VerbPropertiesCE;
            float recoilFactor = (verb.EquipmentSource?.GetStatValue(CE_StatDefOf.CE_RangedWeapon_RecoilMultiplier) ?? 1f)
                + (props?.recoilMultiplier ?? 1f) - 1f;
            values.Recoil = Math.Max(0f, (verbProps?.recoilAmount ?? 0f) * recoilFactor + (props?.recoilOffset ?? 0f));
            if (verbProps?.useEquipmentStatValues == true)
            {
                float recoil = verb.EquipmentSource?.GetStatValue(CE_StatDefOf.Recoil) ?? 0f;
                if (recoil > 0f) values.Recoil = recoil;
            }

            var ammo = Ammo(pawn);
            if (ammo?.UseAmmo == true)
            {
                int perShot = ammo.CurAmmoSet.ammoConsumedPerShot * (verbProps?.ammoConsumedPerShotCount ?? 1);
                values.AmmoCost = shots * (ammo.HasMagazine ? Math.Max(1, perShot) : 1);
                values.HasAmmoForBurst = (ammo.HasMagazine ? ammo.CurMagCount : Reserve(ammo)) >= values.AmmoCost;
            }
            return values;
        }

        public WeaponSummary ForMode(Pawn pawn, Verb verb, CeAimMode mode, WeaponSummary values,
            float recoil)
        {
            if (verb is not Verb_LaunchProjectileCE ranged || GameMode(verb, mode) is not AimMode selection)
                return values;

            var shooter = verb as Verb_ShootCE;
            int aim = shooter?.ShouldAimFor(selection) == true ? (int)Mathf.Lerp(30f, 240f, verb.EffectiveRange / 200f) : 0;
            float sway = shooter?.SwayAmplitudeFor(selection) ?? ranged.SwayAmplitude;
            var props = Projectile(verb)?.projectile as ProjectilePropertiesCE;
            bool spreads = props != null && (!props.isInstant || !props.damageFalloff);
            float spread = spreads ? (verb.EquipmentSource?.GetStatValue(CE_StatDefOf.ShotSpread) ?? 0f) * props.spreadMult : 0f;
            var shots = new CeShotNumbers(sway, spread, recoil, ranged.ShootingAccuracy, values.BurstShots);
            float share = shooter == null || Ammo(pawn)?.HasMagazine == false
                ? 1f : shots.WarmupShare(mode == CeAimMode.SuppressFire);
            int cycle = (int)(values.WarmupTicks * share) + (int)(aim * share) + values.CooldownTicks
                + (values.BurstShots - 1) * values.BurstIntervalTicks;
            values.WarmupTicks += aim;
            values.RangedDps = cycle > 0 ? values.Damage * values.BurstShots * 60f / cycle : 0f;
            values.AccuracyTouch = shots.Accuracy(3f);
            values.AccuracyShort = shots.Accuracy(12f);
            values.AccuracyMedium = shots.Accuracy(25f);
            values.AccuracyLong = shots.Accuracy(40f);
            return values;
        }

        public WeaponSummary Weapon(Verb verb, WeaponSummary values)
        {
            if (verb is not Verb_LaunchProjectileCE) return values;
            ThingDef projectile = Projectile(verb);
            ProjectileProperties props = projectile?.projectile;
            Thing gun = verb.EquipmentSource;
            CePenetration penetration = RoundPenetration(projectile, gun);
            values.BurstShots = Shots(verb);
            if (props != null)
            {
                values.Damage = props.GetDamageAmount(gun);
                values.StoppingPower = props.stoppingPower;
                values.ExplosionRadius = props.explosionRadius;
                values.HitDamageDef = props.damageDef;
                values.ArmorStat = props.damageDef?.armorCategory?.armorRatingStat;
                values.HitDamage = values.Damage;
                values.ArmorPenetration = values.ArmorStat == StatDefOf.ArmorRating_Blunt
                    ? penetration.Blunt : penetration.Sharp;
                values.HitArmorPenetration = values.ArmorPenetration;
            }
            int cycle = values.WarmupTicks + values.CooldownTicks + (values.BurstShots - 1) * values.BurstIntervalTicks;
            values.RangedDps = cycle > 0 ? values.Damage * values.BurstShots * 60f / cycle : 0f;
            return values;
        }

        private static int Shots(Verb verb) =>
            verb is Verb_LaunchProjectileCE ranged ? ranged.ShotsPerBurst : verb.verbProps.burstShotCount;

        public float StandingShotHeight(Pawn pawn) => CE_Utility.GetCollisionBodyFactors(pawn).y * 0.85f;

        public void Candidate(Map map, IntVec3 cell, ref CandidateValues values)
        {
            foreach (IntVec3 offset in GenAdj.AdjacentCells)
            {
                IntVec3 beside = cell + offset;
                if (!beside.InBounds(map)) continue;
                Thing cover = beside.GetCover(map);
                if (cover != null && cover.def.Fillage == FillCategory.Partial && !(cover is Plant))
                    values.CrouchCoverHeight = Math.Max(values.CrouchCoverHeight, CeCover.CoverHeight(cover));
                values.EmbrasureFire |= CeCover.Embrasure(beside.GetEdifice(map));
            }

            values.SuppressionExposure = CE_Utility.GetDangerTracker(map)?.DangerAt(cell) ?? 0f;
            values.SafeReload = values.EnemyLos == 0 && values.SuppressionExposure == 0f;
        }

        private static void MarkDamage(DamageDef def, ref CeVerbValues values)
        {
            values.Emp |= def == DamageDefOf.EMP;
            values.Incendiary |= def?.armorCategory?.defName == "Heat";
        }
    }
}

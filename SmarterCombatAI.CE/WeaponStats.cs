using System;
using CombatExtended;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        public int WeaponCacheKey(Pawn pawn, Verb primary)
        {
            CompAmmoUser ammo = Ammo(pawn);
            CompFireModes modes = Modes(primary);
            unchecked
            {
                int h = 17;
                if (ammo != null)
                {
                    h = h * 31 ^ (ammo.CurrentAmmo?.shortHash ?? 0);
                    h = h * 31 ^ (ammo.SelectedAmmo?.shortHash ?? 0);
                }

                if (modes != null)
                {
                    h = h * 31 ^ ((int)modes.CurrentFireMode * 16 + (int)modes.CurrentAimMode);
                }

                if (primary is Verb_LaunchProjectileCE ranged)
                {
                    h = h * 31 ^ (ranged.Projectile?.shortHash ?? 0);
                }
                if (primary is Verb_ShootCE shooter)
                {
                    // Moving and hunting can change the aim delay without a mode change.
                    if (shooter.ShouldAimFor(modes?.CurrentAimMode ?? AimMode.Snapshot)) h ^= 1;
                    if (pawn.TryGetComp<CompSuppressable>()?.isSuppressed == true) h ^= 2;
                }

                return h;
            }
        }

        private static ThingDef Projectile(Verb verb) =>
            (verb as Verb_LaunchProjectileCE)?.Projectile ?? verb?.verbProps.defaultProjectile;

        private static CePenetration RoundPenetration(ThingDef projectile, Thing weapon)
        {
            if (projectile?.projectile is not ProjectilePropertiesCE props) return default;
            float multiplier = weapon?.GetStatValue(StatDefOf.RangedWeapon_ArmorPenetrationMultiplier) ?? 1f;
            return new CePenetration(props.armorPenetrationSharp * multiplier, props.armorPenetrationBlunt * multiplier);
        }

        public float? WeaponOptionPenetration(ThingDef projectile, Thing weapon)
        {
            if (projectile?.projectile is not ProjectilePropertiesCE props) return null;

            // The switch and pickup rows carry one value per weapon (rwsim describe_weapon).
            CePenetration penetration = RoundPenetration(projectile, weapon);
            return props.damageDef.armorCategory?.armorRatingStat == StatDefOf.ArmorRating_Sharp
                ? penetration.Sharp : penetration.Blunt;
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
                if (projectile.comps != null)
                {
                    for (int i = 0; i < projectile.comps.Count; i++)
                    {
                        if (projectile.comps[i] is CompProperties_Fragments)
                        {
                            values.Shrapnel = true;
                            break;
                        }
                    }
                }
            }

            var verbProps = verb.verbProps as VerbPropertiesCE;
            if (verb is Verb_LaunchProjectileCE ranged && projectile != null)
                values.Recoil = ranged.RecoilAmount;
            var ammo = Ammo(pawn);
            if (ammo?.UseAmmo == true)
            {
                int perShot = ammo.CurAmmoSet.ammoConsumedPerShot * (verbProps?.ammoConsumedPerShotCount ?? 1);
                values.AmmoCost = shots * (ammo.HasMagazine ? Math.Max(1, perShot) : 1);
                values.HasAmmoForBurst = (ammo.HasMagazine ? ammo.CurMagCount : Reserve(ammo)) >= values.AmmoCost;
            }
            return values;
        }

        public WeaponSummary ForMode(Pawn pawn, Verb verb, CeAimMode mode, WeaponSummary values, float recoil)
        {
            if (verb is not Verb_LaunchProjectileCE ranged || GameMode(verb, mode) is not AimMode selection)
                return values;

            // Weapon already describes the held mode. Other slots start from
            // the unmodified warmup so the current aim delay is counted once.
            if (selection == (Modes(verb)?.CurrentAimMode ?? AimMode.Snapshot))
                return values;
            values.WarmupTicks = PawnReader.WarmupTicks(verb, pawn);
            float sway = ranged is Verb_ShootCE gun ? gun.SwayAmplitudeFor(selection) : ranged.SwayAmplitude;
            return InMode(ranged, selection, values, sway, recoil);
        }

        private WeaponSummary InMode(Verb_LaunchProjectileCE verb, AimMode mode, WeaponSummary values, float sway, float recoil)
        {
            var shooter = verb as Verb_ShootCE;
            int aim = shooter?.ShouldAimFor(mode) == true ? (int)Mathf.Lerp(30f, 240f, EffectiveRange(verb) / 200f) : 0;
            var props = Projectile(verb)?.projectile as ProjectilePropertiesCE;
            bool spreads = props != null && (!props.isInstant || !props.damageFalloff);
            float spread = spreads ? (verb.EquipmentSource?.GetStatValue(CE_StatDefOf.ShotSpread) ?? 0f) * props.spreadMult : 0f;
            var shots = new CeShotNumbers(sway, spread, recoil, verb.ShootingAccuracy, values.BurstShots);
            float share = shooter == null || verb.EquipmentSource?.TryGetComp<CompAmmoUser>()?.HasMagazine == false
                ? 1f : shots.WarmupShare(mode == AimMode.SuppressFire);
            int effectiveWarmup = (int)(values.WarmupTicks * share) + (int)(aim * share);
            values.WarmupTicks += aim;
            values.RangedDps = values.RangedDpsFor(effectiveWarmup);
            values.AccuracyTouch = shots.Accuracy(3f);
            values.AccuracyShort = shots.Accuracy(12f);
            values.AccuracyMedium = shots.Accuracy(25f);
            values.AccuracyLong = shots.Accuracy(40f);
            return values;
        }

        private static float MeleePenetration(Verb melee, Pawn pawn)
        {
            if (melee == null) return 0f;
            if (melee is not Verb_MeleeAttackCE attack)
                return melee.verbProps.AdjustedArmorPenetration(melee, pawn);

            StatDef stat = melee.verbProps.meleeDamageDef?.armorCategory?.armorRatingStat;
            return stat == StatDefOf.ArmorRating_Sharp ? attack.ArmorPenetrationSharp : attack.ArmorPenetrationBlunt;
        }

        public WeaponSummary Weapon(Pawn pawn, Verb verb, WeaponSummary values)
        {
            if (pawn != null)
            {
                Verb melee = pawn.kindDef.canMeleeAttack ? DecisionContext.FirstMeleeVerb(pawn) : null;
                values.MeleeArmorPenetration = MeleePenetration(melee, pawn);
                if (verb == null && melee != null)
                {
                    values.HitArmorPenetration = values.MeleeArmorPenetration;
                    values.HitDamageDef = melee.verbProps.meleeDamageDef;
                }
            }

            if (verb == null) return values;
            ThingDef projectile = Projectile(verb);
            ProjectileProperties props = projectile?.projectile;
            Thing gun = verb.EquipmentSource;
            if (props?.damageDef != null && props.damageDef.workerClass != typeof(DamageWorker_Extinguish))
            {
                values.Damage = props.GetDamageAmount(gun);
                values.StoppingPower = props.stoppingPower;
                values.ExplosionRadius = props.explosionRadius;
                values.HitDamageDef = props.damageDef;
                values.ArmorStat = props.damageDef?.armorCategory?.armorRatingStat;
                values.HitDamage = values.Damage;
                values.ArmorPenetration = WeaponOptionPenetration(projectile, gun) ?? values.ArmorPenetration;
                values.HitArmorPenetration = values.ArmorPenetration;
            }
            if (verb is not Verb_LaunchProjectileCE ranged) return values;
            values.BurstShots = Shots(verb);
            AimMode mode = Modes(verb)?.CurrentAimMode ?? AimMode.Snapshot;
            float recoil = projectile != null ? ranged.RecoilAmount : 0f;
            return InMode(ranged, mode, values, ranged.SwayAmplitude, recoil);
        }

        private static int Shots(Verb verb) =>
            verb is Verb_LaunchProjectileCE ranged ? ranged.ShotsPerBurst : verb.verbProps.burstShotCount;

        private static void MarkDamage(DamageDef def, ref CeVerbValues values)
        {
            values.Emp |= def == DamageDefOf.EMP;
            values.Incendiary |= def?.armorCategory != null && def.armorCategory == CE_DamageArmorCategoryDefOf.Heat;
        }
    }
}

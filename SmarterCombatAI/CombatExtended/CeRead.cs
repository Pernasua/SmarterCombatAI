using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal static class CeRead
    {
        private static readonly Type Suppressable = CeAccess.TypeNamed("CompSuppressable");
        private static readonly Type Inventory = CeAccess.TypeNamed("CompInventory");
        private static readonly Type Fragments = CeAccess.TypeNamed("CompProperties_Fragments");
        private static readonly Type Utility = CeAccess.TypeNamed("CE_Utility");
        private static readonly MethodInfo Crouching = CeAccess.Method(Utility, "IsCrouching", typeof(Pawn));
        private static readonly MethodInfo BodyFactors = CeAccess.Method(Utility, "GetCollisionBodyFactors", typeof(Pawn));
        private static readonly MethodInfo GetDanger = CeAccess.Method(Utility, "GetDangerTracker", typeof(Map));
        private static readonly MethodInfo DangerAt = CeAccess.Method(CeAccess.TypeNamed("DangerTracker"), "DangerAt", typeof(IntVec3));
        private static readonly Type ArmorUtility = CeAccess.TypeNamed("ArmorUtilityCE");
        private static readonly MethodInfo PawnArmor = CeAccess.Method(ArmorUtility, "PartialStat", typeof(Pawn), typeof(StatDef), typeof(BodyPartRecord));
        private static readonly MethodInfo ApparelArmor = CeAccess.Method(ArmorUtility, "PartialStat", typeof(Apparel), typeof(StatDef), typeof(BodyPartRecord));

        internal static CePawnValues PawnState(Pawn pawn, Verb primary, bool self)
        {
            ThingComp suppressable = CeAccess.Comp(pawn, Suppressable);
            float suppression = CeAccess.Read<float>(suppressable, "CurrentSuppression");
            float threshold = CeAccess.Read<float>(suppressable, "SuppressionThreshold");
            ThingComp user = CeAmmo.User(pawn);
            int size = CeAmmo.MagazineSize(user);
            bool reloading = CeAmmo.Reloading(pawn);
            var values = new CePawnValues
            {
                Suppression = threshold > 0f ? Mathf.Min(suppression / threshold, 20f) : suppression > 0f ? 20f : 0f,
                Crouching = Crouching?.Invoke(null, new object[] { pawn }) is true,
                Hunkered = CeAccess.Read<bool>(suppressable, "IsHunkering"),
                Magazine = size > 0 ? (float)CeAmmo.MagazineCount(user) / size : 0f,
                Reloading = reloading,
                Sharp = Armor(pawn, StatDefOf.ArmorRating_Sharp),
                Blunt = Armor(pawn, StatDefOf.ArmorRating_Blunt),
            };
            if (self)
            {
                ThingComp inventory = CeAccess.Comp(pawn, Inventory);
                float capacity = CeAccess.Read<float>(inventory, "capacityBulk");
                values.Reserve = (float)CeAmmo.Reserve(user) / Math.Max(size, 1);
                values.Bulk = capacity > 0f ? CeAccess.Read<float>(inventory, "currentBulk") / capacity : 0f;
                if (reloading && pawn.jobs.curDriver?.CurToilIndex == 0)
                    values.ReloadTicks = Math.Max(0, pawn.jobs.curDriver.ticksLeftThisToil);
                values.Sway = CeAccess.Read<float>(primary, "SwayAmplitude");
            }

            return values;
        }

        internal static ArmorRatings ArmorRatingsOf(Pawn pawn, in CePawnValues state) => new ArmorRatings
        {
            Sharp = state.Sharp,
            Blunt = state.Blunt,
            Heat = Armor(pawn, StatDefOf.ArmorRating_Heat),
        };

        internal static float Armor(Pawn pawn, StatDef stat, float? penetration = null) =>
            Armor(pawn, stat, penetration, pawn.apparel?.WornApparel);

        // Armor with the given worn apparel in place of the pawn's (rwsim part_armor over a worn list).
        internal static float Armor(Pawn pawn, StatDef stat, float? penetration, IReadOnlyList<Apparel> worn)
        {
            float total = 0f;
            float coverage = 0f;
            foreach (BodyPartRecord part in pawn.RaceProps.body.AllParts)
            {
                if (part.depth != BodyPartDepth.Outside || (part.coverage < 0.1f
                    && !part.def.tags.Contains(BodyPartTagDefOf.BreathingPathway)
                    && !part.def.tags.Contains(BodyPartTagDefOf.SightSource)))
                {
                    continue;
                }

                float rating = PawnArmor?.Invoke(null, new object[] { pawn, stat, part }) is float natural ? natural : pawn.GetStatValue(stat);
                if (worn != null)
                {
                    for (int i = 0; i < worn.Count; i++)
                    {
                        if (ApparelArmor?.Invoke(null, new object[] { worn[i], stat, part }) is float layer) rating += layer;
                    }
                }

                total += part.coverage * (penetration.HasValue
                    ? CePenetration.DamageShare(rating, penetration.Value, stat == StatDefOf.ArmorRating_Sharp) : rating);
                coverage += part.coverage;
            }

            return coverage > 0f ? total / coverage : penetration.HasValue ? 1f : 0f;
        }

        internal static ThingDef Projectile(Verb verb) =>
            CeAccess.Read<ThingDef>(verb, "Projectile") ?? verb?.verbProps.defaultProjectile;

        internal static CePenetration RoundPenetration(ThingDef projectile, Thing weapon)
        {
            float multiplier = CeAccess.Stat(weapon, "RangedWeapon_ArmorPenetrationMultiplier", 1f);
            return new CePenetration(
                CeAccess.Read<float>(projectile?.projectile, "armorPenetrationSharp") * multiplier,
                CeAccess.Read<float>(projectile?.projectile, "armorPenetrationBlunt") * multiplier);
        }

        internal static CePenetration Penetration(Verb verb) => verb == null ? default(CePenetration)
            : verb.verbProps.IsMeleeAttack
                ? new CePenetration(CeAccess.Read<float>(verb, "ArmorPenetrationSharp"),
                    CeAccess.Read<float>(verb, "ArmorPenetrationBlunt"))
                : RoundPenetration(Projectile(verb), verb.EquipmentSource);

        internal static CeVerbValues VerbState(Pawn pawn, Verb verb)
        {
            var values = new CeVerbValues { Penetration = Penetration(verb), HasAmmoForBurst = true, Pellets = 1 };
            if (verb.verbProps.IsMeleeAttack) return values;
            ThingDef projectile = Projectile(verb);
            ProjectileProperties props = projectile?.projectile;
            int shots = Shots(verb);
            if (props != null)
            {
                values.Pellets = Math.Max(CeAccess.Read<int>(props, "pelletCount", 1), 1);
                float amount = CeAccess.Read<int>(props, "damageAmountBase")
                    * CeAccess.Read<float>(props, "suppressionFactor", 1f)
                    * CeAccess.Read<float>(props, "airborneSuppressionFactor", 1f);
                if (props.explosionRadius == 0f && projectile.comps != null)
                {
                    foreach (CompProperties comp in projectile.comps)
                    {
                        if (comp.GetType().Name == "CompProperties_ExplosiveCE")
                            amount = CeAccess.Read<int>(comp, "damageAmountBase");
                    }
                }

                values.SuppressionPower = Math.Max(0f, amount) * 2f * values.Pellets * shots;
                MarkDamage(props.damageDef, ref values);
                if (CeAccess.Read<IEnumerable>(props, "secondaryDamage") is IEnumerable secondary)
                {
                    foreach (object damage in secondary) MarkDamage(CeAccess.Read<DamageDef>(damage, "def"), ref values);
                }

                values.Shrapnel = Fragments != null && projectile.comps?.Exists(Fragments.IsInstanceOfType) == true;
            }

            float recoilFactor = CeAccess.Stat(verb.EquipmentSource, "CE_RangedWeapon_RecoilMultiplier", 1f)
                + CeAccess.Read<float>(props, "recoilMultiplier", 1f) - 1f;
            values.Recoil = Math.Max(0f, CeAccess.Read<float>(verb.verbProps, "recoilAmount") * recoilFactor
                + CeAccess.Read<float>(props, "recoilOffset"));
            if (CeAccess.Read<bool>(verb.verbProps, "useEquipmentStatValues"))
            {
                float recoil = CeAccess.Stat(verb.EquipmentSource, "Recoil");
                if (recoil > 0f) values.Recoil = recoil;
            }
            ThingComp user = CeAmmo.User(pawn);
            if (CeAccess.Read<bool>(user, "UseAmmo"))
            {
                bool magazine = CeAmmo.MagazineSize(user) > 0;
                int perShot = CeAccess.Read<int>(CeAccess.Read<object>(user, "CurAmmoSet"), "ammoConsumedPerShot", 1)
                    * CeAccess.Read<int>(verb.verbProps, "ammoConsumedPerShotCount", 1);
                values.AmmoCost = shots * (magazine ? Math.Max(1, perShot) : 1);
                values.HasAmmoForBurst = (magazine ? CeAmmo.MagazineCount(user) : CeAmmo.Reserve(user)) >= values.AmmoCost;
            }

            return values;
        }

        internal static WeaponSummary ForMode(Pawn pawn, Verb verb, CeAimMode mode, WeaponSummary values,
            float recoil)
        {
            object value = CeAttacks.GameMode(verb, mode);
            if (value == null) return values;
            var aimMethod = CeAccess.Method(verb.GetType(), "ShouldAimFor", value.GetType());
            var swayMethod = CeAccess.Method(verb.GetType(), "SwayAmplitudeFor", value.GetType());
            var args = new[] { value };
            int aim = aimMethod?.Invoke(verb, args) is true ? (int)Mathf.Lerp(30f, 240f, verb.EffectiveRange / 200f) : 0;
            float sway = swayMethod?.Invoke(verb, args) is float computed ? computed : CeAccess.Read<float>(verb, "SwayAmplitude");
            ProjectileProperties props = Projectile(verb)?.projectile;
            bool spreads = !CeAccess.Read<bool>(props, "isInstant") || !CeAccess.Read<bool>(props, "damageFalloff");
            float spread = spreads ? CeAccess.Stat(verb.EquipmentSource, "ShotSpread") * CeAccess.Read<float>(props, "spreadMult") : 0f;
            float shooting = CeAccess.Read<float>(verb, "ShootingAccuracy");
            var shots = new CeShotNumbers(sway, spread, recoil, shooting, values.BurstShots);
            ThingComp user = CeAmmo.User(pawn);
            float share = aimMethod == null || user != null && CeAmmo.MagazineSize(user) <= 0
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

        internal static WeaponSummary Weapon(Verb verb, WeaponSummary values)
        {
            if (!CeAttacks.IsRanged(verb)) return values;
            ProjectileProperties props = Projectile(verb)?.projectile;
            Thing gun = verb.EquipmentSource;
            CePenetration penetration = RoundPenetration(Projectile(verb), gun);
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

        internal static int Shots(Verb verb) => CeAccess.Read<int>(verb, "ShotsPerBurst", verb.verbProps.burstShotCount);

        internal static bool Embrasure(Thing thing) =>
            thing?.def.passability == Traversability.Impassable && thing.def.Fillage == FillCategory.Partial;

        internal static float CoverHeight(Thing thing) => thing == null || thing is Building_Door door && door.Open
            ? 0f : thing.def.Fillage == FillCategory.Full ? 2f : thing.def.fillPercent;

        internal static float StandingShotHeight(Pawn pawn) =>
            BodyFactors?.Invoke(null, new object[] { pawn }) is Vector2 size ? size.y * 0.85f : 0f;

        internal static void Candidate(Map map, IntVec3 cell, ref CandidateValues values)
        {
            foreach (IntVec3 offset in GenAdj.AdjacentCells)
            {
                IntVec3 beside = cell + offset;
                if (!beside.InBounds(map)) continue;
                Thing cover = beside.GetCover(map);
                if (cover != null && cover.def.Fillage == FillCategory.Partial && !(cover is Plant))
                    values.CrouchCoverHeight = Math.Max(values.CrouchCoverHeight, CoverHeight(cover));
                values.EmbrasureFire |= Embrasure(beside.GetEdifice(map));
            }

            object danger = GetDanger?.Invoke(null, new object[] { map });
            if (danger != null && DangerAt?.Invoke(danger, new object[] { cell }) is float exposure)
                values.SuppressionExposure = exposure;
            values.SafeReload = values.EnemyLos == 0 && values.SuppressionExposure == 0f;
        }

        private static void MarkDamage(DamageDef def, ref CeVerbValues values)
        {
            values.Emp |= def == DamageDefOf.EMP;
            values.Incendiary |= def?.armorCategory?.defName == "Heat";
        }
    }
}

using System;
using System.Collections.Generic;
using CombatExtended;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        public bool IsAmbientDamage(DamageDef def) =>
            def?.GetModExtension<DamageDefExtensionCE>()?.isAmbientDamage == true;

        public bool TryBurstHitChance(Verb verb, Pawn target, out float chance)
        {
            if (verb is not Verb_LaunchProjectileCE launchVerb)
            {
                chance = 0f;
                return false;
            }

            Thing caster = launchVerb.caster;
            if (caster == null || target == null || !CanHitTargetFrom(launchVerb, caster.Position, new LocalTargetInfo(target)))
            {
                chance = 0f;
                return true;
            }

            chance = ComputeBurstHitChance(launchVerb, caster.Position, target, target.Position,
                CE_Utility.GetBoundsFor(target), new CollisionVertical(target).HeightRange);
            return true;
        }

        public bool TryCandidateBurstHitChance(Verb verb, IntVec3 casterCell, Pawn target, IntVec3 targetCell,
            bool targetPlacedOnCandidateCell, out bool hasLine, out float chance)
        {
            if (verb is not Verb_LaunchProjectileCE launchVerb)
            {
                hasLine = false;
                chance = 0f;
                return false;
            }

            Thing caster = launchVerb.caster;
            if (caster?.Map == null || target == null)
            {
                hasLine = false;
                chance = 0f;
                return true;
            }

            LocalTargetInfo shootTarget = !targetPlacedOnCandidateCell || targetCell == target.Position
                ? new LocalTargetInfo(target)
                : new LocalTargetInfo(targetCell);
            if (!TryFindShootLine(launchVerb, casterCell, shootTarget, ignoreRange: false, out _))
            {
                hasLine = false;
                chance = 0f;
                return true;
            }

            hasLine = true;
            if (!targetPlacedOnCandidateCell)
            {
                chance = ComputeBurstHitChance(launchVerb, casterCell, target, targetCell,
                    CE_Utility.GetBoundsFor(target), new CollisionVertical(target).HeightRange);
                return true;
            }

            bool crouches = target.RaceProps.Humanlike && !target.Downed;
            FloatRange body = PawnCollisionVerticalAt(target, caster.Map, targetCell, crouches);
            float width = CE_Utility.GetCollisionWidth(target);
            var box = new Bounds(targetCell.ToVector3Shifted(), new Vector3(width, body.max - body.min, width));
            chance = ComputeBurstHitChance(launchVerb, casterCell, target, targetCell, box, body);
            return true;
        }

        private static float SafeStat(Thing thing, StatDef stat) =>
            stat.Worker.IsDisabledFor(thing) ? stat.valueIfMissing : thing.GetStatValue(stat);

        private float ComputeBurstHitChance(Verb_LaunchProjectileCE launchVerb, IntVec3 root, Thing target,
            IntVec3 targetCell, Bounds targetBounds, FloatRange victimRange)
        {
            Thing caster = launchVerb.caster;
            Map map = caster.Map;
            Thing equip = launchVerb.EquipmentSource;
            CompFireModes modes = Modes(launchVerb);
            AimMode mode = modes?.CurrentAimMode ?? AimMode.Snapshot;

            bool ignoreMaluses = equip != null
                && equip.TryGetComp(out CompUniqueWeapon unique)
                && unique.IgnoreAccuracyMaluses;

            Pawn shooterPawn = launchVerb.ShooterPawn;
            Thing shooter = shooterPawn ?? caster;
            StatDef accStat = shooter is Pawn ? StatDefOf.ShootingAccuracyPawn : StatDefOf.ShootingAccuracyTurret;
            float shootingAccuracy = Mathf.Min(SafeStat(shooter, accStat), 4.5f);
            float aimingAccuracy = Mathf.Min(SafeStat(shooter, CE_StatDefOf.AimingAccuracy), 1.5f);
            float sightsEfficiency = equip != null ? equip.GetStatValue(CE_StatDefOf.SightsEfficiency) : 1f;
            bool blindFiring = shooterPawn != null && !shooterPawn.health.capacities.CapableOf(PawnCapacityDefOf.Sight);

            float swayFactor = equip != null ? equip.GetStatValue(CE_StatDefOf.SwayFactor) : 1f;
            float baseSway = Mathf.Max(0f, (4.5f - shootingAccuracy) * swayFactor);
            float sway = baseSway;
            if (launchVerb is Verb_ShootCE shootCe)
            {
                float swaySights = blindFiring ? 0f : sightsEfficiency;
                if (shootCe.ShouldAimFor(mode))
                {
                    sway = baseSway * Mathf.Max(0f, 1f - aimingAccuracy) / Mathf.Max(1f, swaySights);
                }
                else if (shooterPawn?.TryGetComp<CompSuppressable>()?.isSuppressed == true)
                {
                    sway = baseSway * 1.5f;
                }
            }

            if (blindFiring)
            {
                sightsEfficiency = 0f;
            }

            float shotDist = (targetCell - root).LengthHorizontal;
            float maxRange = CeVerbCache.Range(launchVerb);
            LightingTracker lighting = map.GetLightingTracker();
            float glow = lighting != null
                ? lighting.CombatGlowAtFor(root, targetCell)
                : map.glowGrid.GroundGlowAt(targetCell);
            float lightingShift = CE_Utility.GetLightingShift(shooter, glow);
            float weatherShift = !ignoreMaluses && (!root.Roofed(map) || !targetCell.Roofed(map))
                ? 1f - map.weatherManager.CurWeatherAccuracyMultiplier
                : 0f;

            ThingDef projectile = launchVerb.Projectile;
            ProjectileProperties projBase = projectile?.projectile;
            ProjectilePropertiesCE propsCe = projBase as ProjectilePropertiesCE;
            bool isInstant = propsCe?.isInstant == true;

            float shotHeight = launchVerb is Verb_ShootCE && isInstant && projBase?.flyOverhead == true
                ? 4f
                : new CollisionVertical(caster).shotHeight;

            float shotSpeed;
            CompCharges charges = launchVerb.CompCharges;
            if (charges != null)
            {
                LocalTargetInfo curTarg = launchVerb.CurrentTarget;
                shotSpeed = curTarg.IsValid && propsCe != null
                    && charges.GetChargeBracket((curTarg.Cell - caster.Position).LengthHorizontal,
                        shotHeight, propsCe.GravityPerWidth, out Vector2 bracket)
                    ? bracket.x
                    : -1f;
            }
            else
            {
                shotSpeed = projBase?.speed ?? 0f;
            }

            float spreadMult = propsCe?.spreadMult ?? 0f;
            float spreadDegrees = (equip != null ? equip.GetStatValue(CE_StatDefOf.ShotSpread) : 0f) * spreadMult;

            CoverAndSmokeFrom(map, caster, root, target, targetCell, isInstant,
                out Thing cover, out float coverMax, out float smokeDensity, out bool roofed);
            if (ignoreMaluses)
            {
                smokeDensity = 0f;
            }

            float circularMissRadius = 0f;
            float indirectFireShift = 0f;
            if (launchVerb is Verb_ShootMortarCE)
            {
                float mortarRange = launchVerb.verbProps.range;
                if (charges != null && propsCe != null
                    && charges.GetChargeBracket(shotDist, shotHeight, propsCe.GravityPerWidth, out Vector2 bracket))
                {
                    mortarRange = bracket.y;
                }

                float rangePercent = mortarRange > 0f ? shotDist / mortarRange : 0f;
                float factor = rangePercent <= 0.5f ? 1f - rangePercent : 0.5f + ((rangePercent - 0.5f) / 2f);
                circularMissRadius = (launchVerb.VerbPropsCE?.circularError ?? 0f) * factor;
                if (launchVerb is Verb_ShootFlareCE)
                {
                    circularMissRadius *= 0.4f;
                }

                ArtilleryMarker marker = FindArtilleryMarker(map, target, targetCell);
                if (marker != null)
                {
                    aimingAccuracy = marker.aimingAccuracy;
                    sightsEfficiency = marker.sightsEfficiency;
                    weatherShift = marker.weatherShift;
                    lightingShift = marker.lightingShift;
                }
                else if (shotDist > 75f || !GenSight.LineOfSight(root, targetCell, map, skipFirstCell: true))
                {
                    indirectFireShift = (launchVerb.VerbPropsCE?.indirectFirePenalty ?? 0f) * shotDist;
                    weatherShift = 0f;
                    lightingShift = 0f;
                }
            }

            float accuracyFactor = (1.5f - aimingAccuracy) / sightsEfficiency;
            float lightingRangeMult = CE_Utility.LightingRangeMultiplier(shotDist);
            float environmentShift = ((blindFiring ? 1f : lightingShift) * 7f + weatherShift * 1.5f) * lightingRangeMult + smokeDensity;
            float se = sightsEfficiency < 0.02f ? 0.02f : sightsEfficiency;
            float visibilityShift = environmentShift * (shotDist / 50f / se) * (2f - aimingAccuracy);
            float distShift = shotDist * (shotDist / Math.Max(maxRange, 20f)) * Mathf.Min(accuracyFactor * 0.5f, 0.8f);

            float scale = shotDist * Mathf.Deg2Rad;
            bool spreads = propsCe == null || !(propsCe.isInstant && propsCe.damageFalloff);
            float spread = spreads ? spreadDegrees * scale * 0.5f : 0f;
            float circle = (visibilityShift + circularMissRadius + indirectFireShift) / Mathf.Sqrt(6f);

            var bearing = new Vector2(targetCell.x - root.x, targetCell.z - root.z);
            if (bearing.sqrMagnitude > 0f)
            {
                bearing = bearing.normalized;
            }

            float leadSide = 0f;
            float leadAlong = 0f;
            if (target is Pawn moving && !blindFiring && moving.Spawned && moving.pather != null && moving.pather.Moving
                && (moving.stances?.stunner == null || !moving.stances.stunner.Stunned))
            {
                var heading = new Vector2(moving.pather.nextCell.x - moving.Position.x, moving.pather.nextCell.z - moving.Position.z);
                if (heading.sqrMagnitude > 0f && shotSpeed > 0f)
                {
                    heading = heading.normalized;
                    float leadDist = CE_Utility.GetMoveSpeed(moving) * (shotDist / shotSpeed);
                    float blindOrLit = blindFiring ? 1f : lightingShift;
                    float leadShift = leadDist * Mathf.Min(accuracyFactor * 0.25f, 2.5f)
                        + Mathf.Min(blindOrLit * lightingRangeMult * leadDist * 0.25f, blindFiring ? 100f : 2.0f)
                        + Mathf.Min((blindFiring ? 0f : smokeDensity) * 0.5f, 2.0f);
                    float lead = leadShift / Mathf.Sqrt(3f);
                    float cross = Mathf.Abs(heading.x * bearing.y - heading.y * bearing.x);
                    leadSide = lead * cross;
                    leadAlong = lead * Mathf.Sqrt(Mathf.Max(0f, 1f - cross * cross));
                }
            }

            float sigmaSide = Mathf.Sqrt(spread * spread + circle * circle + leadSide * leadSide);
            bool suppressing = mode == AimMode.SuppressFire;
            float aimHeight = TargetHeightFor(caster, launchVerb, modes, projBase, propsCe, target,
                coverMax, roofed, suppressing, shootingAccuracy, victimRange);

            float slope = 0f;
            if (shotDist > 0f)
            {
                slope = (aimHeight - shotHeight) / shotDist;
                if (shotSpeed > 0f && propsCe != null)
                {
                    slope -= propsCe.GravityPerWidth * shotDist / (2f * shotSpeed * shotSpeed);
                }
            }

            float rangeError = Mathf.Sqrt(distShift * distShift / 3f + circle * circle + leadAlong * leadAlong);
            float rangeRise = Mathf.Abs(slope) * rangeError;
            float sigmaUp = Mathf.Sqrt(spread * spread + rangeRise * rangeRise);

            Vector3 size = targetBounds.size;
            float width = bearing.sqrMagnitude == 0f
                ? Mathf.Max(size.x, size.z)
                : size.x * Mathf.Abs(bearing.y) + size.z * Mathf.Abs(bearing.x);
            float low = victimRange.min;
            if (cover != null)
            {
                low = Mathf.Max(low, coverMax);
            }

            var errors = new CeShotErrors
            {
                Distance = shotDist,
                SwaySide = sway * scale,
                SwayUp = 0.25f * sway * scale,
                SigmaSide = sigmaSide,
                SigmaUp = sigmaUp,
                ShootingAccuracy = shootingAccuracy,
                Recoil = Recoil(launchVerb, propsCe),
                Shots = Math.Max(Shots(launchVerb), 1),
                Width = width,
                AimHeight = aimHeight,
                Low = low,
                Top = victimRange.max,
            };
            return CeShotNumbers.BurstHitShare(in errors);
        }

        private static ArtilleryMarker FindArtilleryMarker(Map map, Thing target, IntVec3 targetCell)
        {
            ThingDef markerDef = DefDatabase<ThingDef>.GetNamedSilentFail(ArtilleryMarker.MarkerDef);
            if (markerDef == null)
            {
                return null;
            }

            if (target != null && target.HasAttachment(markerDef))
            {
                return target.GetAttachment(markerDef) as ArtilleryMarker;
            }

            return targetCell.InBounds(map) ? targetCell.GetFirstThing(map, markerDef) as ArtilleryMarker : null;
        }

        private static void CoverAndSmokeFrom(Map map, Thing caster, IntVec3 root, Thing targetThing,
            IntVec3 targetCell, bool isInstant, out Thing highestCover, out float highestCoverHeight,
            out float smokeDensity, out bool roofed)
        {
            highestCover = null;
            highestCoverHeight = 0f;
            smokeDensity = 0f;
            roofed = false;

            int sx = targetCell.x;
            int sz = targetCell.z;
            int ex = root.x;
            int ez = root.z;
            int absDx = ex >= sx ? ex - sx : sx - ex;
            int absDz = ez >= sz ? ez - sz : sz - ez;
            int totalCells = 1 + absDx + absDz;
            if (totalCells < 3)
            {
                return;
            }

            int endCell = isInstant ? totalCells : totalCells / 2;
            bool sideOnEqual = sx != ex ? sx < ex : sz < ez;
            int stepX = ex > sx ? 1 : -1;
            int stepZ = ez > sz ? 1 : -1;
            int error = absDx - absDz;
            int dx2 = absDx << 1;
            int dz2 = absDz << 1;
            int x = sx;
            int z = sz;
            int w = map.Size.x;
            int h = map.Size.z;
            bool checkGas = map.gasGrid.CalculateGasEffects;
            bool casterAtRoot = root == caster.Position;

            for (int i = 0; i < endCell; i++)
            {
                if ((uint)x < (uint)w && (uint)z < (uint)h)
                {
                    int cdx = x - ex;
                    int cdz = z - ez;
                    bool adj8 = cdx >= -1 && cdx <= 1 && cdz >= -1 && cdz <= 1 && (cdx != 0 || cdz != 0);
                    if (!adj8)
                    {
                        var cell = new IntVec3(x, 0, z);
                        if (checkGas && cell.AnyGas(map, GasType.BlindSmoke))
                        {
                            smokeDensity += GasUtility.BlindingGasAccuracyPenalty;
                        }

                        if (!roofed)
                        {
                            roofed = map.roofGrid.RoofAt(cell) != null;
                        }

                        if (isInstant || i <= totalCells / 2)
                        {
                            Pawn pawn = cell.GetFirstPawn(map);
                            Thing cover = pawn ?? cell.GetCover(map);
                            if (cover != null
                                && cover != targetThing
                                && (cover != caster || casterAtRoot)
                                && cover.def.Fillage == FillCategory.Partial
                                && !cover.IsPlant()
                                && cover is not Building_TrapExplosive)
                            {
                                float height = CeVerbCache.CollisionHeight(cover);
                                if (highestCover == null || highestCoverHeight < height)
                                {
                                    highestCover = cover;
                                    highestCoverHeight = height;
                                }
                            }
                        }
                    }
                }

                if (error > 0 || (error == 0 && sideOnEqual))
                {
                    x += stepX;
                    error -= dz2;
                }
                else
                {
                    z += stepZ;
                    error += dx2;
                }
            }
        }

        private static float TargetHeightFor(Thing caster, Verb_LaunchProjectileCE verb, CompFireModes modes,
            ProjectileProperties projBase, ProjectilePropertiesCE propsCe, Thing targetThing,
            float coverMax, bool roofed, bool suppressing, float shootingAccuracy, FloatRange victimRange)
        {
            if (projBase?.flyOverhead == true)
            {
                return coverMax;
            }

            FloatRange range = victimRange;
            float victimMin = victimRange.min;
            float victimMax = victimRange.max;
            float victimBottom = victimMax * CollisionVertical.BodyRegionBottomHeight;
            float victimMiddle = victimMax * CollisionVertical.BodyRegionMiddleHeight;

            if (range.min < coverMax)
            {
                range.min = coverMax;
                if (range.max <= coverMax && (suppressing || verb.VerbPropsCE?.ignorePartialLoSBlocker == true))
                {
                    range.max = coverMax * 2f;
                }
            }
            else if (targetThing is Pawn victimPawn)
            {
                range.min = victimBottom;
                range.max = victimMiddle;
                bool appropriateAimMode = !suppressing;
                bool isTurretMannable = caster.TryGetComp<CompMannable>() != null;
                bool isAccurate = shootingAccuracy >= 2.45f || isTurretMannable;
                if (isAccurate)
                {
                    Faction shooterFaction = (caster as Pawn)?.Faction ?? caster.Faction;
                    if (shooterFaction == Faction.OfPlayer && (modes == null || modes.targetMode != TargettingMode.automatic))
                    {
                        if (appropriateAimMode)
                        {
                            if (modes != null && modes.targetMode == TargettingMode.head)
                            {
                                range.min = victimMiddle;
                                range.max = victimMax;
                            }
                            else if (modes != null && modes.targetMode == TargettingMode.legs)
                            {
                                range.min = victimMin;
                                range.max = victimBottom;
                            }
                            else
                            {
                                range.min = victimBottom;
                                range.max = victimMiddle;
                            }
                        }
                    }
                    else if (victimPawn.kindDef?.RaceProps?.Humanlike == true)
                    {
                        if (appropriateAimMode)
                        {
                            BodyPartRecord torso = null;
                            BodyPartRecord head = null;
                            BodyPartRecord leg = null;
                            foreach (BodyPartRecord part in victimPawn.health.hediffSet.GetNotMissingParts())
                            {
                                if (torso == null && part.IsCorePart)
                                {
                                    torso = part;
                                }

                                if (head == null && part.def.defName == "Head")
                                {
                                    head = part;
                                }

                                if (leg == null && part.def.defName == "Leg")
                                {
                                    leg = part;
                                }
                            }

                            if (torso != null)
                            {
                                head ??= torso;
                                leg ??= torso;
                                List<Apparel> worn = victimPawn.apparel?.WornApparel;
                                Apparel torsoArmor = BestSharpArmor(worn, torso, out float torsoRating);
                                Apparel helmet = BestSharpArmor(worn, head, out float helmetRating);
                                Apparel legArmor = BestSharpArmor(worn, leg, out float legRating);

                                float torsoVal = torsoArmor != null ? torsoRating : 0.1f;
                                float helmetValZero = helmet != null ? helmetRating : 0f;
                                float helmetValMin = helmet != null ? helmetRating : 0.1f;
                                float legVal = legArmor != null ? legRating : 0f;
                                float pen = propsCe?.armorPenetrationSharp ?? 0f;

                                Apparel targeted = torsoArmor;
                                float targetedVal = torsoArmor != null ? torsoRating : 0f;
                                bool torsoStronger = torsoVal >= helmetValZero;
                                bool piercesTorso = pen >= torsoVal;
                                if (torsoStronger && !piercesTorso)
                                {
                                    targeted = helmet;
                                    targetedVal = helmetValZero;
                                }

                                bool legsWeaker = targetedVal >= legVal + 4f;
                                bool piercesHelmet = pen >= helmetValMin;
                                if (legsWeaker && !piercesHelmet && !piercesTorso)
                                {
                                    targeted = legArmor;
                                }

                                if (targeted == helmet)
                                {
                                    range.min = victimMiddle;
                                    range.max = victimMax;
                                }
                                else if (targeted == legArmor)
                                {
                                    range.min = victimMin;
                                    range.max = victimBottom;
                                }
                            }
                        }
                        else
                        {
                            range.min = victimMiddle;
                            range.max = victimMax;
                        }
                    }
                }
            }

            float height = (range.min + range.max) * 0.5f;
            if (propsCe != null)
            {
                height += propsCe.aimHeightOffset;
            }

            if (height > CollisionVertical.WallCollisionHeight && roofed)
            {
                height = CollisionVertical.WallCollisionHeight;
            }

            return height;
        }

        private static Apparel BestSharpArmor(List<Apparel> worn, BodyPartRecord part, out float bestRating)
        {
            bestRating = 0f;
            if (worn == null || worn.Count == 0)
            {
                return null;
            }

            Apparel best = null;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel item = worn[i];
                if (!item.def.apparel.CoversBodyPart(part))
                {
                    continue;
                }

                float rating = item.GetStatValue(StatDefOf.ArmorRating_Sharp);
                if (best == null || rating > bestRating)
                {
                    best = item;
                    bestRating = rating;
                }
            }

            return best;
        }

        private static FloatRange PawnCollisionVerticalAt(Pawn pawn, Map map, IntVec3 cell, bool crouching)
        {
            float collisionHeight = CE_Utility.GetCollisionBodyFactors(pawn).y;
            float shotHeightOffset = collisionHeight * (1f - CollisionVertical.BodyRegionMiddleHeight);
            float heightAdjust = pawn.Flying ? 1f : 0f;

            if (crouching)
            {
                float crouchHeight = CollisionVertical.BodyRegionBottomHeight * collisionHeight;
                if (map != null)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        IntVec3 curCell = cell + GenAdj.AdjacentCells[i];
                        if (!curCell.InBounds(map))
                        {
                            continue;
                        }

                        Thing adjCover = curCell.GetCover(map);
                        if (adjCover != null && adjCover.def.Fillage == FillCategory.Partial && !adjCover.IsPlant())
                        {
                            float adjHeight = CeVerbCache.CollisionHeight(adjCover) - heightAdjust;
                            if (adjHeight > crouchHeight)
                            {
                                crouchHeight = adjHeight;
                            }
                        }
                    }
                }

                collisionHeight = Mathf.Min(collisionHeight, crouchHeight + 0.01f + shotHeightOffset);
            }

            float edificeHeight = 0f;
            if (map != null && cell.InBounds(map))
            {
                Thing edifice = cell.GetCover(map);
                if (edifice != null && edifice != pawn && !edifice.IsPlant())
                {
                    edificeHeight = CeVerbCache.CollisionHeight(edifice);
                }
            }

            return new FloatRange(
                Mathf.Min(edificeHeight, edificeHeight + collisionHeight) + heightAdjust,
                Mathf.Max(edificeHeight, edificeHeight + collisionHeight) + heightAdjust);
        }
    }
}

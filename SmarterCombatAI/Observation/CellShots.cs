using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Hit chances between cells a pawn could stand on (rwsim sight/shot_report.cpp hit_report_for with
    /// cells), for the candidate rows' my_hit_chance and their_hit_chance.
    /// </summary>
    internal static class CellShots
    {
        /// <summary>
        /// ShotReport.HitReportFor with the caster standing on <paramref name="casterCell"/> and the
        /// target on <paramref name="targetCell"/> (rwsim sight/shot_report.cpp hit_report_for with
        /// cells): the caster's and the target's own stats, size and posture, and the geometry of
        /// the two cells (distance, cover, weather, the shot line and blind smoke on it). Returns
        /// false when the verb has no shot line between the cells: Verb.TryFindShootLineFromTo at the
        /// target itself where it stands, else at its cell, within the verb's range and the target
        /// thing's minimum range (VerbProperties.EffectiveMinRange: a standing hostile pawn is never
        /// shot from beside it). The chance is TotalEstimatedHitChance.
        /// </summary>
        public static bool TryHitChance(Thing caster, Verb verb, IntVec3 casterCell, Thing target, IntVec3 targetCell, out float chance)
        {
            chance = 0f;
            Map map = caster.Map;
            LocalTargetInfo placed = targetCell == target.Position ? new LocalTargetInfo(target) : new LocalTargetInfo(targetCell);
            ShootLine line;
            if (verb.verbProps.IsMeleeAttack || verb.EffectiveRange <= 1.42f)
            {
                if (!verb.TryFindShootLineFromTo(casterCell, placed, out line))
                {
                    return false;
                }
            }
            else
            {
                CellRect rect = placed.HasThing ? placed.Thing.OccupiedRect() : CellRect.SingleCell(placed.Cell);
                if (verb.OutOfRange(casterCell, new LocalTargetInfo(target), rect)
                    || !verb.TryFindShootLineFromTo(casterCell, placed, out line, ignoreRange: true))
                {
                    return false;
                }
            }

            float distance = (targetCell - casterCell).LengthHorizontal;
            bool ignoreMaluses = verb.EquipmentSource != null && verb.EquipmentSource.TryGetComp(out CompUniqueWeapon unique)
                && unique.IgnoreAccuracyMaluses;
            float shooter = verb.verbProps.canGoWild ? ShotReport.HitFactorFromShooter(caster, distance) : 1f;
            float equipment = verb.verbProps.GetHitChanceFactor(verb.EquipmentSource, distance);
            float cover = CoverUtility.CalculateOverallBlockChance(placed, casterCell, map);
            float gas = 1f;
            if (!ignoreMaluses)
            {
                foreach (IntVec3 point in line.Points())
                {
                    if (point.AnyGas(map, GasType.BlindSmoke))
                    {
                        gas = 0.7f;
                        break;
                    }
                }
            }

            float weather = !ignoreMaluses && (!casterCell.Roofed(map) || !targetCell.Roofed(map))
                ? map.weatherManager.CurWeatherAccuracyMultiplier
                : 1f;
            float size;
            float posture = 1f;
            float execution = 1f;
            if (target is Pawn pawn)
            {
                size = pawn.BodySize;
                bool lying = pawn.GetPosture() != PawnPosture.Standing;
                if (distance >= 4.5f && lying)
                {
                    posture = 0.5f;
                }

                if (distance <= 3.9f && lying)
                {
                    execution = 7.5f;
                }
            }
            else
            {
                size = target.def.fillPercent * target.def.size.x * target.def.size.z * 2.5f;
            }

            size = Mathf.Clamp(size, 0.5f, 2f);
            float standard = shooter * equipment * weather * gas * execution + DarknessOffset(caster, target);
            if (standard < 0.0201f)
            {
                standard = 0.0201f;
            }

            chance = Mathf.Clamp01(standard * size * posture * (1f - cover));
            return true;
        }

        // ShotReport.HitReportFor's offsetFromDarkness (Ideology): the caster's accuracy offset for
        // the light the target thing stands in.
        private static float DarknessOffset(Thing caster, Thing target)
        {
            if (!ModsConfig.IdeologyActive)
            {
                return 0f;
            }

            if (DarknessCombatUtility.IsOutdoorsAndLit(target))
            {
                return caster.GetStatValue(StatDefOf.ShootingAccuracyOutdoorsLitOffset);
            }

            if (DarknessCombatUtility.IsOutdoorsAndDark(target))
            {
                return caster.GetStatValue(StatDefOf.ShootingAccuracyOutdoorsDarkOffset);
            }

            if (DarknessCombatUtility.IsIndoorsAndDark(target))
            {
                return caster.GetStatValue(StatDefOf.ShootingAccuracyIndoorsDarkOffset);
            }

            if (DarknessCombatUtility.IsIndoorsAndLit(target))
            {
                return caster.GetStatValue(StatDefOf.ShootingAccuracyIndoorsLitOffset);
            }

            return 0f;
        }
    }
}

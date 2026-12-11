using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using SmarterCombatAI.CombatExtended;
using SmarterCombatAI.Control;
using SmarterCombatAI.Observation;
using Verse;
using UnityEngine;
using Verse.AI;

namespace SmarterCombatAI.Replay
{
    internal static class ReplayState
    {
        private record Cell(string Terrain, string Roof, bool Walkable, bool Water, float SnowDepth, string Foundation);

        private static readonly Type CeProjectile = CeAccess.TypeNamed("ProjectileCE");
        private static readonly Type CeSuppressable = CeAccess.TypeNamed("CompSuppressable");
        private static readonly AccessTools.FieldRef<Thing, int> PawnTickDelta =
            AccessTools.FieldRefAccess<Thing, int>("tickDelta");
        private static readonly AccessTools.FieldRef<Hediff, bool> CausesNoPain =
            AccessTools.FieldRefAccess<Hediff, bool>("causesNoPain");

        private static readonly AccessTools.FieldRef<Building_TurretGun, int> TurretWarmupTicks =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstWarmupTicksLeft");
        private static readonly AccessTools.FieldRef<Building_TurretGun, int> TurretCooldownTicks =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstCooldownTicksLeft");

        internal readonly record struct MapConditions(float SkyGlow, float WeatherMoveSpeedMultiplier, float WeatherAccuracyMultiplier);

        internal static MapConditions ReadMapConditions(Map map) => new MapConditions(
            map.skyManager.CurSkyGlow, map.weatherManager.CurMoveSpeedMultiplier, map.weatherManager.CurWeatherAccuracyMultiplier);

        internal static object MapIdentity(Map map) => new
        {
            Id = map.uniqueID,
            Tile = map.Tile.ToString(),
            Width = map.Size.x,
            Height = map.Size.z,
            OwnerFactionId = FightClock.OwnerOf(map)?.loadID,
            Biome = map.Biome?.defName,
            Weather = map.weatherManager.curWeather?.defName,
            WeatherAccuracyMultiplier = map.weatherManager.CurWeatherAccuracyMultiplier,
            WeatherMoveSpeedMultiplier = map.weatherManager.CurMoveSpeedMultiplier,
            SkyGlow = map.skyManager.CurSkyGlow,
        };

        internal static object MapStart(Map map, IEnumerable<Faction> factions)
        {
            bool orbital = ModsConfig.OdysseyActive && map.Biome.inVacuum;
            var cells = new Cell[map.Size.x * map.Size.z];
            for (int i = 0; i < cells.Length; i++)
            {
                IntVec3 cell = map.cellIndices.IndexToCell(i);
                TerrainDef terrain = map.terrainGrid.TerrainAt(i);
                cells[i] = new Cell(terrain?.defName, map.roofGrid.RoofAt(cell)?.defName,
                    cell.Walkable(map), terrain?.IsWater == true, map.snowGrid.GetDepth(cell), orbital ? map.terrainGrid.FoundationAt(cell)?.defName : null);
            }

            return new
            {
                Width = map.Size.x,
                Height = map.Size.z,
                Cells = cells,
                InVacuum = orbital,
                Buildings = map.listerThings.AllThings.Where(t => t is Building || t is Plant && t.def.Fillage != FillCategory.None)
                    .Select(Structure).ToArray(),
                GroundItems = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                    .Where(t => t.def.category == ThingCategory.Item).Select(t => new { t.Position.x, t.Position.z, Item = Item(t) }).ToArray(),
                Factions = factions.Select(faction => new
                {
                    Id = faction.loadID,
                    Def = faction.def.defName,
                    faction.IsPlayer,
                    HostileTo = factions.Where(other => faction.HostileTo(other)).Select(other => other.loadID).ToArray(),
                }).ToArray(),
            };
        }

        internal static object PawnState(Pawn pawn, int? side, bool full, bool combatExtended)
        {
            Job job = pawn.CurJob;
            LocalTargetInfo target = job?.targetA ?? LocalTargetInfo.Invalid;
            LocalTargetInfo second = job?.targetB ?? LocalTargetInfo.Invalid;
            Verb primary = BrainVerbs.Primary(pawn);
            var busy = pawn.stances?.curStance as Stance_Busy;
            Verb verb = busy?.verb ?? job?.verbToUse;
            IntVec3 position = pawn.PositionHeld;
            return new
            {
                Id = pawn.thingIDNumber,
                Def = pawn.def.defName,
                Kind = pawn.kindDef?.defName,
                Faction = pawn.Faction?.def.defName,
                FactionId = pawn.Faction?.loadID,
                Side = side,
                Player = pawn.Faction?.IsPlayer == true,
                X = Coordinate(position, position.x),
                Z = Coordinate(position, position.z),
                Facing = pawn.Rotation.AsInt,
                Hp = Finite(pawn.health.summaryHealth.SummaryHealthPercent),
                Pain = Finite(pawn.health.hediffSet.PainTotal),
                Downed = pawn.Downed,
                Dead = pawn.Dead,
                Spawned = pawn.Spawned,
                Flying = BrainDirector.Flying.Contains(pawn),
                Drafted = pawn.Drafted,
                FireAtWill = pawn.drafter?.FireAtWill,
                SelfTend = full && pawn.playerSettings != null ? pawn.playerSettings.selfTend : (bool?)null,
                Gender = pawn.gender.ToString(),
                AgeBiologicalTicks = full ? pawn.ageTracker?.AgeBiologicalTicks : null,
                Growth = full ? pawn.ageTracker?.Growth : null,
                Childhood = full ? pawn.story?.Childhood?.defName : null,
                Adulthood = full ? pawn.story?.Adulthood?.defName : null,
                Xenotype = full ? pawn.genes?.Xenotype?.defName : null,
                Posture = pawn.GetPosture().ToString(),
                MentalState = pawn.MentalStateDef?.defName,
                Moving = pawn.pather?.Moving == true,
                Job = job?.def?.defName,
                JobAbility = job?.ability?.def.defName,
                JobStartTick = job?.startTick,
                ExpiryInterval = job?.expiryInterval,
                CheckOverrideOnExpire = job?.checkOverrideOnExpire,
                UpdateRate = pawn.Spawned ? pawn.UpdateRateTicks : (int?)null,
                TickDelta = full ? PawnTickDelta(pawn) : (int?)null,
                JobTargetId = target.Thing?.thingIDNumber,
                JobTargetX = X(target),
                JobTargetZ = Z(target),
                JobDestinationId = second.Thing?.thingIDNumber,
                JobDestinationX = X(second),
                JobDestinationZ = Z(second),
                JobPlayerForced = job?.playerForced,
                Stance = pawn.stances?.curStance?.GetType().Name,
                StanceTicks = busy?.ticksLeft,
                StanceTargetId = busy?.focusTarg.Thing?.thingIDNumber,
                StanceTargetX = busy != null ? X(busy.focusTarg) : null,
                StanceTargetZ = busy != null ? Z(busy.focusTarg) : null,
                Verb = VerbName(verb),
                PrimaryVerb = VerbName(primary),
                VerbState = verb?.state.ToString(),
                Burning = pawn.HasAttachment(ThingDefOf.Fire),
                Hediffs = pawn.health.hediffSet.hediffs.Select(hediff => HediffState(hediff, pawn.RaceProps.body)).ToArray(),
                Psyfocus = pawn.psychicEntropy?.CurrentPsyfocus,
                Entropy = pawn.psychicEntropy?.EntropyValue,
                Ce = combatExtended ? CeState(pawn, primary) : null,
                Skills = full ? pawn.skills?.skills.Select(skill => new
                {
                    Def = skill.def.defName,
                    skill.Level,
                    Passion = skill.passion.ToString(),
                }).ToArray() : null,
                Traits = full ? pawn.story?.traits.allTraits.Select(trait => new
                {
                    Def = trait.def.defName,
                    trait.Degree,
                    trait.Suppressed,
                }).ToArray() : null,
                Weapon = Item(pawn.equipment?.Primary),
                Equipment = full ? pawn.equipment?.AllEquipmentListForReading.Select(Item).ToArray() : null,
                Apparel = full ? pawn.apparel?.WornApparel.Select(Item).ToArray() : null,
                Inventory = full ? pawn.inventory?.innerContainer.Select(Item).ToArray() : null,
                Abilities = pawn.abilities?.AllAbilitiesForReading.Select(ability => new
                {
                    Def = ability.def.defName,
                    ability.CooldownTicksRemaining,
                    Charges = ability.UsesCharges ? ability.RemainingCharges : (int?)null,
                    Psycast = ability is Psycast,
                }).ToArray(),
                Genes = full ? pawn.genes?.GenesListForReading.Select(gene => new
                {
                    Def = gene.def.defName,
                    gene.Active,
                    Xenogene = pawn.genes.Xenogenes.Contains(gene),
                }).ToArray() : null,
            };
        }

        internal record EffectState(List<object> Projectiles, List<object> Explosions, List<object> Fires,
            List<object> Smoke, List<object> Shields);

        internal static EffectState Effects(Map map)
        {
            var projectiles = new List<object>();
            var explosions = new List<object>();
            var fires = new List<object>();
            var shields = new List<object>();
            foreach (Thing thing in map.listerThings.AllThings)
            {
                if (thing is Projectile projectile)
                {
                    projectiles.Add(ProjectileState(projectile, projectile.ExactPosition, projectile.Launcher, projectile.intendedTarget));
                }
                else if (CeProjectile?.IsInstanceOfType(thing) == true)
                {
                    projectiles.Add(ProjectileState(thing, CeAccess.Read<Vector3>(thing, "ExactPosition", thing.DrawPos),
                        CeAccess.Read<Thing>(thing, "launcher"), CeAccess.Read(thing, "intendedTarget", LocalTargetInfo.Invalid)));
                }
                else if (thing is Explosion explosion)
                {
                    explosions.Add(new
                    {
                        Id = explosion.thingIDNumber,
                        X = explosion.Position.x, Z = explosion.Position.z,
                        explosion.radius, Damage = explosion.damType?.defName,
                        explosion.damAmount,
                    });
                }
                else if (thing is Fire fire)
                {
                    fires.Add(new { Id = fire.thingIDNumber, fire.PositionHeld.x, fire.PositionHeld.z, Size = Finite(fire.fireSize) });
                }

                if (thing is ThingWithComps withComps && withComps.GetComp<CompProjectileInterceptor>() is { } interceptor)
                {
                    shields.Add(new { Id = thing.thingIDNumber, Def = thing.def.defName, thing.Position.x, thing.Position.z, interceptor.Active });
                }
            }

            var smoke = new List<object>();
            if (map.gasGrid.CalculateGasEffects)
            {
                int count = map.Size.x * map.Size.z;
                for (int i = 0; i < count; i++)
                {
                    // GasGrid packs smoke into the low byte, followed by toxic, rot and deadlife gases.
                    byte density = map.gasGrid.DensityAt(map.cellIndices.IndexToCell(i), GasType.BlindSmoke);
                    if (density != 0) smoke.Add(new { X = i % map.Size.x, Z = i / map.Size.x, Density = density });
                }
            }

            return new EffectState(projectiles, explosions, fires, smoke, shields);
        }

        internal static object HediffState(Hediff hediff, BodyDef body)
        {
            HediffComp_GetsPermanent permanence = hediff.TryGetComp<HediffComp_GetsPermanent>();
            HediffComp_TendDuration tend = hediff.TryGetComp<HediffComp_TendDuration>();
            return new
            {
                Def = hediff.def.defName,
                Part = hediff.Part?.def.defName,
                PartIndex = hediff.Part != null ? body.AllParts.IndexOf(hediff.Part) : (int?)null,
                Severity = Finite(hediff.Severity),
                AgeTicks = hediff.ageTicks,
                Permanent = hediff.IsPermanent(),
                Fresh = hediff is Hediff_MissingPart missing ? missing.IsFresh : (bool?)null,
                PainCategory = permanence != null ? (int)permanence.PainCategory : (int?)null,
                CausesNoPain = CausesNoPain(hediff),
                PainOffset = Finite(hediff.PainOffset),
                HealthImpact = Finite(hediff.SummaryHealthPercentImpact),
                TendQuality = tend?.tendQuality,
                TendTicks = tend?.tendTicksLeft,
            };
        }

        private static object ProjectileState(Thing thing, Vector3 position, Thing launcher, LocalTargetInfo target) => new
        {
            Id = thing.thingIDNumber,
            Def = thing.def.defName,
            X = Finite(position.x),
            Z = Finite(position.z),
            LauncherId = launcher?.thingIDNumber,
            TargetId = target.Thing?.thingIDNumber,
            TargetX = X(target),
            TargetZ = Z(target),
        };

        internal static string VerbName(Verb verb) => verb?.verbProps?.verbClass?.Name ?? verb?.GetType().Name;

        internal static int? X(LocalTargetInfo target) => target.IsValid ? Coordinate(target.Cell, target.Cell.x) : null;
        internal static int? Z(LocalTargetInfo target) => target.IsValid ? Coordinate(target.Cell, target.Cell.z) : null;
        internal static float? Finite(float value) => float.IsFinite(value) ? value : null;
        private static int? Coordinate(IntVec3 cell, int value) => cell.IsValid ? value : null;

        private static object Structure(Thing thing)
        {
            var door = thing as Building_Door;
            var turret = thing as Building_Turret;
            var turretGun = thing as Building_TurretGun;
            return new
            {
                Id = thing.thingIDNumber,
                Def = thing.def.defName,
                Stuff = thing.Stuff?.defName,
                Kind = door != null ? "door" : turret != null ? "turret" : CeRead.Embrasure(thing) ? "embrasure"
                    : thing.def.Fillage == FillCategory.Full ? "wall" : thing.def.Fillage == FillCategory.Partial ? "cover" : "building",
                X = thing.Position.x,
                Z = thing.Position.z,
                Rotation = thing.Rotation.AsInt,
                FactionId = thing.Faction?.loadID,
                Faction = thing.Faction?.def.defName,
                Hp = thing.def.useHitPoints ? thing.HitPoints : (int?)null,
                MaxHp = thing.def.useHitPoints ? thing.MaxHitPoints : (int?)null,
                Open = door?.Open,
                HoldOpen = door?.HoldOpen,
                PowerOn = thing.TryGetComp<CompPowerTrader>()?.PowerOn,
                TurretWarmupTicks = turretGun == null ? (int?)null : TurretWarmupTicks(turretGun),
                TurretCooldownTicks = turretGun == null ? (int?)null : TurretCooldownTicks(turretGun),
                Fuel = thing.TryGetComp<CompRefuelable>()?.Fuel,
                Cover = thing.def.fillPercent,
                Passability = thing.def.passability.ToString(),
                Occupied = thing.OccupiedRect().Select(cell => new { cell.x, cell.z }).ToArray(),
                Weapon = turret?.AttackVerb?.EquipmentSource?.def.defName,
                TargetId = turret?.CurrentTarget.Thing?.thingIDNumber,
            };
        }

        private static object Item(Thing thing)
        {
            if (thing == null) return null;
            return new
            {
                Id = thing.thingIDNumber,
                Def = thing.def.defName,
                Stuff = thing.Stuff?.defName,
                Hp = thing.def.useHitPoints ? thing.HitPoints : (int?)null,
                MaxHp = thing.def.useHitPoints ? thing.MaxHitPoints : (int?)null,
                Quality = thing.TryGetQuality(out QualityCategory quality) ? quality.ToString() : null,
                Count = thing.stackCount,
                Utility = thing is Apparel apparel && apparel.GetComp<CompApparelVerbOwner>()?.AllVerbs.Count > 0,
            };
        }

        private static object CeState(Pawn pawn, Verb primary)
        {
            var user = CeAmmo.User(pawn);
            var suppressable = CeAccess.Comp(pawn, CeSuppressable);
            return new
            {
                Ammo = CeAccess.Read<ThingDef>(user, "CurrentAmmo")?.defName,
                SelectedAmmo = CeAccess.Read<ThingDef>(user, "SelectedAmmo")?.defName,
                Magazine = user != null ? CeAmmo.MagazineCount(user) : (int?)null,
                MagazineSize = user != null ? CeAmmo.MagazineSize(user) : (int?)null,
                Reloading = CeAmmo.Reloading(pawn),
                ReloadTicks = CeAmmo.Reloading(pawn) ? pawn.jobs.curDriver?.ticksLeftThisToil : null,
                Suppression = suppressable != null ? Finite(CeAccess.Read<float>(suppressable, "CurrentSuppression")) : null,
                SuppressionThreshold = suppressable != null ? Finite(CeAccess.Read<float>(suppressable, "SuppressionThreshold")) : null,
                Suppressed = suppressable != null ? CeAccess.Read<bool>(suppressable, "isSuppressed") : (bool?)null,
                Hunkered = suppressable != null ? CeAccess.Read<bool>(suppressable, "IsHunkering") : (bool?)null,
                AimMode = CeAccess.Read<object>(CeAttacks.Modes(primary), "CurrentAimMode")?.ToString(),
            };
        }
    }
}

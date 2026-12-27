using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Observation;
using SmarterCombatAI.Settings;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace SmarterCombatAI.Control
{
    /// <summary>Shares threat and coverage scans among pawns on this map. Rebuilt after loading.</summary>
    internal sealed class CombatMap : MapComponent
    {
        private const int UncoveredScanIntervalTicks = 15;

        private sealed class Side
        {
            public readonly List<Thing> Threats = new List<Thing>(16);
            public bool ThreatsCollected;
            public bool? HasThreat;
            public bool GapChecked;
            public Pawn Gap;
            public int LastGapReport = -1;

            public void Reset()
            {
                Threats.Clear();
                ThreatsCollected = false;
                HasThreat = null;
                // A leap temporarily removes the attacker from AllPawnsSpawned.
                // Keep the same handoff until it lands, when SpawnSetup refreshes the scan.
                GapChecked = Gap != null && !Gap.Dead && !Gap.Destroyed && BrainDirector.Flying.Contains(Gap);
                if (!GapChecked)
                    Gap = null;
            }
        }

        private struct LordEngagementSummary
        {
            public int MinTicksSinceHarmed;
            public int MinTicksSinceAttacked;
            public bool AnyTargeted;
        }

        private readonly Dictionary<int, Side> sides = new Dictionary<int, Side>();
        private readonly Dictionary<int, LordEngagementSummary> lordSummaryById = new Dictionary<int, LordEngagementSummary>();
        private readonly List<Pawn> uncovered = new List<Pawn>(16);
        private int uncoveredTick = -1;
        private int scanTick = -1;
        private int engagementMemory;
        private bool allowUncoveredAllies;
        private bool listeningForMapChanges;

        internal ShelteredWork.MapShelterSnapshot Shelter;

        internal MapBuildingCache Buildings { get; }
        internal readonly HashSet<CompHunterDrone> HunterDrones = new();

        public CombatMap(Map map) : base(map)
        {
            Buildings = new MapBuildingCache(map);
        }

        public override void FinalizeInit()
        {
            // The step-by-step map generator can finalize the same map more than once.
            if (listeningForMapChanges) return;

            map.events.BuildingSpawned += BuildingChanged;
            map.events.BuildingDespawned += BuildingChanged;
            map.events.DoorOpened += DoorChanged;
            map.events.DoorClosed += DoorChanged;
            listeningForMapChanges = true;
        }

        private void BuildingChanged(Building building)
        {
            Buildings.InvalidateBuildings();
            if (building.def.IsEdifice())
            {
                MapGeometryMirror.OnEdificeChanged(map, building);
                Shelter = null;
            }
        }

        private void DoorChanged(Building_Door door)
        {
            MapGeometryMirror.OnDoorToggled(door);
            Shelter = null;
        }

        public override void MapRemoved()
        {
            map.events.BuildingSpawned -= BuildingChanged;
            map.events.BuildingDespawned -= BuildingChanged;
            map.events.DoorOpened -= DoorChanged;
            map.events.DoorClosed -= DoorChanged;
            listeningForMapChanges = false;
            ModelHost.Source?.ResetObservations(map);
            CeDetector.Api?.ClearVerbCache();
            MapGeometryMirror.Forget(map);
            PawnArmor.Clear();
            Targets.ClearStaticCache();
        }

        internal void PawnsChanged(Pawn pawn, bool spawned)
        {
            // Spawning and despawning can happen between two decisions in the same tick.
            uncoveredTick = -1;
            scanTick = -1;
            Shelter = null;

            // Keep the hazard scan independent of the number of pawns on the map.
            CompHunterDrone drone = pawn.GetComp<CompHunterDrone>();
            if (drone == null) return;
            if (spawned)
                HunterDrones.Add(drone);
            else
                HunterDrones.Remove(drone);
        }

        private Side SideFor(Faction faction, int tick, BrainSettings settings)
        {
            if (scanTick != tick || engagementMemory != settings.EngagementMemoryTicks
                || allowUncoveredAllies != settings.AllowUncoveredAllies)
            {
                foreach (Side side in sides.Values)
                {
                    side.Reset();
                }
                lordSummaryById.Clear();
                scanTick = tick;
                engagementMemory = settings.EngagementMemoryTicks;
                allowUncoveredAllies = settings.AllowUncoveredAllies;
            }

            if (!sides.TryGetValue(faction.loadID, out Side result))
            {
                result = new Side();
                sides.Add(faction.loadID, result);
            }
            return result;
        }

        internal CombatReason Engagement(Pawn pawn, DutyControl control, int tick, BrainSettings settings, bool local)
        {
            Faction faction = pawn.Faction;
            if (faction == null)
            {
                return CombatReason.None;
            }

            Side side = SideFor(faction, tick, settings);
            if (local)
            {
                if (!side.ThreatsCollected)
                {
                    CombatSense.CollectActiveThreats(map, faction, tick, engagementMemory, side.Threats);
                    side.ThreatsCollected = true;
                    side.HasThreat = side.Threats.Count > 0;
                }
                return EvaluateLocalEngagement(pawn, control, tick, side.Threats);
            }

            side.HasThreat ??= CombatSense.HasActiveThreat(map, faction, tick, engagementMemory);
            if (side.HasThreat.Value)
            {
                return CombatReason.ThreatOnMap;
            }

            CombatSignals signals = CombatSense.PersonalSignals(pawn, true, tick, engagementMemory);
            return InCombatRule.Evaluate(signals, engagementMemory);
        }

        private LordEngagementSummary GetLordEngagementSummary(Lord lord, List<Thing> threats, int tick)
        {
            if (lord == null)
            {
                return new LordEngagementSummary
                {
                    MinTicksSinceHarmed = int.MaxValue,
                    MinTicksSinceAttacked = int.MaxValue,
                };
            }

            if (lordSummaryById.TryGetValue(lord.loadID, out LordEngagementSummary cached))
            {
                return cached;
            }

            var summary = new LordEngagementSummary
            {
                MinTicksSinceHarmed = int.MaxValue,
                MinTicksSinceAttacked = int.MaxValue,
            };

            List<Pawn> owned = lord.ownedPawns;
            for (int i = 0; i < owned.Count; i++)
            {
                Pawn member = owned[i];
                if (member == null || !member.Spawned || member.Dead || member.mindState == null)
                {
                    continue;
                }

                int sinceHarmed = tick - member.mindState.lastHarmTick;
                if (sinceHarmed >= 0 && sinceHarmed < summary.MinTicksSinceHarmed)
                {
                    summary.MinTicksSinceHarmed = sinceHarmed;
                }

                if (!CrewsOverheadMortar(member))
                {
                    int sinceAttacked = tick - member.mindState.lastAttackTargetTick;
                    if (sinceAttacked >= 0 && sinceAttacked < summary.MinTicksSinceAttacked)
                    {
                        summary.MinTicksSinceAttacked = sinceAttacked;
                    }
                }
            }

            for (int i = 0; i < threats.Count; i++)
            {
                if (CombatSense.TargetsAnyInLord(threats[i], lord))
                {
                    summary.AnyTargeted = true;
                    break;
                }
            }

            lordSummaryById[lord.loadID] = summary;
            return summary;
        }

        private static bool CrewsOverheadMortar(Pawn pawn)
        {
            Building_Turret turret = MountOrders.CrewedTurret(pawn);
            return turret != null && (MountOrders.IsMortar(turret) || MountOrders.TurretProjectileOverhead(turret));
        }

        private CombatReason EvaluateLocalEngagement(Pawn pawn, DutyControl control, int tick, List<Thing> threats)
        {
            IntVec3 anchor = control.HasArea ? control.AreaCenter : pawn.Position;
            IntVec3 pawnPos = pawn.Position;
            float nearestAnchorSq = float.PositiveInfinity;
            float nearestPawnSq = float.PositiveInfinity;
            bool pawnTargeted = false;
            Lord lord = pawn.GetLord();
            bool proximityBlocked = lord?.CurLordToil is LordToil_Siege or LordToil_Stage;
            float pawnRadius = control.EngagementMode == LocalEngagementMode.CloseDefenseOnly
                ? RaidControlRules.SiegeBuilderCloseRadiusCells
                : RaidControlRules.PawnLocalEngagementCells;

            for (int i = 0; i < threats.Count; i++)
            {
                Thing threat = threats[i];
                float anchorSq = (threat.Position - anchor).LengthHorizontalSquared;
                if (anchorSq < nearestAnchorSq)
                {
                    nearestAnchorSq = anchorSq;
                }

                float pawnSq = (threat.Position - pawnPos).LengthHorizontalSquared;
                if (pawnSq < nearestPawnSq)
                {
                    nearestPawnSq = pawnSq;
                }

                // A hidden colonist behind a mountain shouldn't interrupt raid preparation.
                // Keep the actual distances for direct targeting and recent damage.
                if (proximityBlocked && (anchorSq <= control.LocalEngageRadius * control.LocalEngageRadius
                    || pawnSq <= pawnRadius * pawnRadius)
                    && GenSight.LineOfSight(pawnPos, threat.Position, map, skipFirstCell: true))
                {
                    proximityBlocked = false;
                }

                if (!pawnTargeted && CombatSense.Targets(threat, pawn))
                {
                    pawnTargeted = true;
                }
            }

            LordEngagementSummary summary = GetLordEngagementSummary(lord, threats, tick);
            var signals = new LocalEngagementSignals
            {
                Mode = control.EngagementMode,
                NearestThreatToAnchor = Mathf.Sqrt(nearestAnchorSq),
                NearestThreatToPawn = Mathf.Sqrt(nearestPawnSq),
                EngageRadius = control.LocalEngageRadius,
                ProximityBlocked = proximityBlocked,
                SquadTargeted = summary.AnyTargeted,
                MinSquadTicksSinceHarmed = summary.MinTicksSinceHarmed,
                MinSquadTicksSinceAttacked = summary.MinTicksSinceAttacked,
                PawnTargeted = pawnTargeted,
                PawnTicksSinceHarmed = pawn.mindState != null ? tick - pawn.mindState.lastHarmTick : int.MaxValue,
                PawnTicksSinceAttacked = pawn.mindState != null && !CrewsOverheadMortar(pawn)
                    ? tick - pawn.mindState.lastAttackTargetTick
                    : int.MaxValue,
            };
            return RaidControlRules.Evaluate(signals, engagementMemory);
        }

        internal Pawn FindFightGap(Pawn pawn, int tick, BrainSettings settings)
        {
            Faction faction = pawn.Faction;
            if (faction == null)
            {
                return null;
            }

            Side side = SideFor(faction, tick, settings);
            if (!side.GapChecked)
            {
                RefreshUncovered(tick);
                side.Gap = FirstGap(pawn, faction, tick);
                side.GapChecked = true;
            }
            return side.Gap;
        }

        private void RefreshUncovered(int tick)
        {
            if (uncoveredTick >= 0 && tick >= uncoveredTick && tick - uncoveredTick < UncoveredScanIntervalTicks)
            {
                return;
            }

            uncovered.Clear();
            foreach (Pawn other in map.mapPawns.AllPawnsSpawned)
            {
                if (Coverage.CachedGapOf(other, tick, BrainDirector.CoverageRecheckTicks).Length > 0)
                {
                    uncovered.Add(other);
                }
            }
            uncoveredTick = tick;
        }

        private Pawn FirstGap(Pawn pawn, Faction faction, int tick)
        {
            // Dormant, incapacitated and peaceful pawns do not send a squad back to vanilla.
            foreach (Pawn other in uncovered)
            {
                if (CombatSense.IsActiveHostileCombatant(other, faction, tick, engagementMemory)
                    && !Coverage.CanObserveNative(other))
                {
                    return other;
                }
            }

            if (!allowUncoveredAllies)
            {
                foreach (Pawn other in uncovered)
                {
                    if (other != pawn && other.Spawned && Coverage.IsUnsupportedAlly(other, faction, tick, engagementMemory))
                    {
                        return other;
                    }
                }
            }
            return null;
        }

        internal void ReportFightGap(Pawn pawn, Pawn found, int tick)
        {
            // Report the first sighting, then stay quiet until the fight has ended.
            Faction faction = pawn.Faction;
            Side side = sides[faction.loadID];
            if (side.LastGapReport < 0 || tick - side.LastGapReport > engagementMemory)
            {
                string role = found.HostileTo(faction) ? "enemy" : "ally";
                string gap = Coverage.CachedGapOf(found, tick, BrainDirector.CoverageRecheckTicks);
                Log.Message($"[SmarterCombatAI] {faction.Name} on {map} returns to vanilla AI while the {role} {found.LabelShort} ({gap}) is fighting.");
                BrainTrace.Simple(TraceKind.Fallback, pawn, "fight " + role, found, gap);
            }
            side.LastGapReport = tick;
        }
    }
}

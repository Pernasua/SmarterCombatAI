using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Demos;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// Lets a controlled colonist keep working in a secure room. Pathfinding workers only read
    /// the published door IDs, never the map's regions or a mutable collection.
    /// </summary>
    internal static class ShelteredWork
    {
        private const int CacheLifetimeTicks = 30;

        internal sealed class MapShelterSnapshot
        {
            public readonly int Tick;
            public readonly HashSet<Region> HostileRegions;
            public readonly HashSet<int> ExteriorDoorIds;
            public readonly List<IntVec3> HostilePositions;
            public readonly bool HasHostiles;

            public MapShelterSnapshot(int tick, HashSet<Region> hostileRegions,
                HashSet<int> exteriorDoorIds, List<IntVec3> hostilePositions)
            {
                Tick = tick;
                HostileRegions = hostileRegions;
                ExteriorDoorIds = exteriorDoorIds;
                HostilePositions = hostilePositions;
                HasHostiles = hostilePositions.Count > 0;
            }
        }

        private static readonly Dictionary<int, HashSet<int>> EmptyActive = new Dictionary<int, HashSet<int>>(0);

        // Atomically swapped immutable map: pawn.thingIDNumber -> immutable ExteriorDoorIds set.
        // Safe for lock-free reads from PathGridDoorsBlockedJob worker threads.
        private static volatile Dictionary<int, HashSet<int>> activeDoorBlocks = EmptyActive;

        // RimWorld reopens the menu while validating a click. Keep the outer selection intact
        // and let background pathfinding keep using the normal shelter rules.
        [ThreadStatic]
        private static List<Pawn> menuPawns;

        internal static List<Pawn> BeginMenu(List<Pawn> selectedPawns)
        {
            List<Pawn> previous = menuPawns;
            menuPawns = activeDoorBlocks.Count == 0 ? null : selectedPawns?.FindAll(IsActive);
            if (menuPawns != null)
            {
                foreach (Pawn pawn in menuPawns)
                    pawn.Map?.reachability.ClearCacheFor(pawn);
            }

            return previous;
        }

        internal static void EndMenu(List<Pawn> previous)
        {
            List<Pawn> selected = menuPawns;
            menuPawns = previous;
            if (selected == null)
                return;

            foreach (Pawn pawn in selected)
            {
                if (Actuator.PlayerOrderActive(pawn))
                    Exit(BrainControl.StateOf(pawn), interruptJob: false);
                else
                    pawn.Map?.reachability.ClearCacheFor(pawn);
            }
        }

        internal static void ResetStaticCache()
        {
            activeDoorBlocks = EmptyActive;
        }

        internal static bool IsActive(Pawn pawn)
        {
            return pawn != null && activeDoorBlocks.ContainsKey(pawn.thingIDNumber);
        }

        /// <summary>
        /// Lock-free, thread-safe check called from ForbidUtility.IsForbiddenToPass (main thread and
        /// RimWorld 1.7 PathGridDoorsBlockedJob worker threads). Returns true only for closed exterior
        /// doors bordering hostile-reachable regions while this pawn is actively yielding to sheltered
        /// peacetime work.
        /// </summary>
        internal static bool IsDoorForbidden(Pawn pawn, Building_Door door)
        {
            Dictionary<int, HashSet<int>> table = activeDoorBlocks;
            if (table.Count == 0 || pawn == null || door == null || menuPawns?.Contains(pawn) == true)
                return false;

            return table.TryGetValue(pawn.thingIDNumber, out HashSet<int> doors)
                && doors.Contains(door.thingIDNumber);
        }

        /// <summary>
        /// Main-thread check used by JobGiver_BrainIntent: returns true when this undrafted colonist
        /// should yield to RimWorld's peacetime think-tree inside its sealed shelter.
        /// </summary>
        internal static bool ShouldYield(Pawn pawn)
        {
            if (DemoMatch.Active != null || pawn == null)
            {
                return false;
            }

            BrainPawnState state = BrainControl.StateOf(pawn);
            if (state == null)
            {
                return false;
            }

            return RefreshAccess(state, Find.TickManager?.TicksGame ?? 0);
        }

        /// <summary>Recheck the shelter before scheduling this tick's decisions.</summary>
        internal static void RefreshPawn(BrainPawnState state, int tick)
        {
            if (state == null)
            {
                return;
            }

            Pawn pawn = state.Pawn;
            if (DemoMatch.Active != null || pawn == null || !pawn.Spawned || pawn.Dead)
            {
                if (state.ShelteredWorkActive)
                {
                    Exit(state, interruptJob: false);
                }

                return;
            }

            // Only evaluate undrafted humanlike player colonists; zero work for raiders, mechs, drafted pawns.
            if (pawn.Drafted || pawn.Faction?.IsPlayer != true || !pawn.RaceProps.Humanlike)
            {
                if (state.ShelteredWorkActive)
                {
                    Exit(state, interruptJob: false);
                }

                return;
            }

            bool wasActive = state.ShelteredWorkActive;
            bool eligible = RefreshAccess(state, tick);

            if (wasActive && !eligible)
            {
                // Shelter breached, door opened/bashed, or enemy gained LOS: snap back to combat immediately.
                if (pawn.jobs != null && !Actuator.RunsIntentJob(pawn) && !Actuator.PlayerOrderActive(pawn, state.GearJobId))
                {
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                }

                BrainDirector.NotifyEvent(pawn, DecisionEvent.Hazard);
            }
            else if (!wasActive && eligible && Actuator.RunsIntentJob(pawn))
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }

        /// <summary>Exits sheltered peacetime work immediately (on active combat order or pawn release).</summary>
        internal static void Exit(BrainPawnState state, bool interruptJob)
        {
            if (state == null || !state.ShelteredWorkActive)
            {
                return;
            }

            SetBlockedDoors(state, null);

            Pawn pawn = state.Pawn;
            if (interruptJob && pawn != null && pawn.Spawned && !pawn.Dead && pawn.jobs != null
                && !Actuator.RunsIntentJob(pawn) && !Actuator.PlayerOrderActive(pawn, state.GearJobId))
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }

        private static bool Evaluate(BrainPawnState state, int tick, out MapShelterSnapshot snapshot)
        {
            snapshot = null;
            Pawn pawn = state.Pawn;
            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.Drafted
                || pawn.Faction?.IsPlayer != true || !pawn.RaceProps.Humanlike)
            {
                return false;
            }

            if (!state.Controlled || !ControlTable.ForPawn(pawn).Controlled || Actuator.PlayerOrderActive(pawn))
            {
                return false;
            }

            if (state.GearJobId >= 0 || state.CarryTakee != null)
            {
                return false;
            }

            if (pawn.mindState?.meleeThreat != null)
                return false;

            if (pawn.stances?.curStance is Stance_Busy busy && !IsOpeningDoor(busy))
            {
                return false;
            }

            int sinceHarm = pawn.mindState == null ? int.MaxValue : tick - pawn.mindState.lastHarmTick;
            if (!ShelteredWorkRules.CanWork(state.Intent.Kind, sinceHarm))
                return false;

            Map map = pawn.Map;
            snapshot = GetOrBuildSnapshot(map, pawn.Faction, tick);
            if (snapshot == null || !snapshot.HasHostiles)
            {
                return false;
            }

            Region reg = pawn.Position.GetRegion(map, RegionType.Set_Passable);
            if (reg == null || !reg.valid || snapshot.HostileRegions.Contains(reg))
            {
                return false;
            }

            if (reg.IsDoorway && (reg.door == null || snapshot.ExteriorDoorIds.Contains(reg.door.thingIDNumber)))
            {
                return false;
            }

            // Never yield if any active hostile currently has direct line-of-sight (e.g. embrasure window).
            List<IntVec3> hostiles = snapshot.HostilePositions;
            for (int i = 0; i < hostiles.Count; i++)
            {
                IntVec3 hp = hostiles[i];
                if ((hp - pawn.Position).LengthHorizontalSquared <= 64f * 64f
                    && GenSight.LineOfSight(hp, pawn.Position, map, skipFirstCell: true))
                {
                    return false;
                }
            }

            return true;
        }

        // Pawn_PathFollower uses a weaponless cooldown while it waits for a door to open.
        private static bool IsOpeningDoor(Stance_Busy stance)
        {
            return stance is Stance_Cooldown && stance.neverAimWeapon
                && stance.verb == null && stance.focusTarg.Thing is Building_Door;
        }

        private static bool IsClosedDoor(Region region)
        {
            // Hostiles can enter an open door even when it will close soon and FreePassage is false.
            Building_Door door = region.door;
            return door != null && !door.Open && !door.FreePassage;
        }

        private static MapShelterSnapshot GetOrBuildSnapshot(Map map, Faction playerFaction, int tick)
        {
            CombatMap combat = map.GetComponent<CombatMap>();
            MapShelterSnapshot cached = combat.Shelter;
            if (cached != null && tick >= cached.Tick && tick - cached.Tick < CacheLifetimeTicks)
            {
                return cached;
            }

            var hostileRegions = new HashSet<Region>();
            var exteriorDoorIds = new HashSet<int>();
            var hostilePositions = new List<IntVec3>(16);
            int engagementMemory = BrainControl.Settings?.EngagementMemoryTicks ?? InCombatRule.DefaultEngagementMemoryTicks;

            var entrySeeds = new List<Region>(16);

            foreach (IAttackTarget target in map.attackTargetsCache.TargetsHostileToFaction(playerFaction))
            {
                Thing thing = CombatSense.ActiveThreat(target, playerFaction, tick, engagementMemory);
                if (thing == null)
                {
                    continue;
                }

                hostilePositions.Add(thing.Position);
                Region reg = thing.Position.GetRegion(map, RegionType.Set_Passable);
                if (reg != null && reg.valid)
                {
                    entrySeeds.Add(reg);
                }

                // If a hostile is actively attacking/bashing a door, treat both sides of that door as
                // unsafe so colonists immediately snap to combat rather than working behind a door under attack.
                if (thing is Pawn attacker && attacker.CurJob != null
                    && attacker.CurJob.targetA.Thing is Building_Door bashedDoor && bashedDoor.Spawned)
                {
                    Region doorReg = bashedDoor.Position.GetRegion(map, RegionType.Set_All);
                    if (doorReg != null && doorReg.valid)
                    {
                        hostileRegions.Add(doorReg);
                        foreach (Region nb in doorReg.Neighbors)
                        {
                            if (nb != null && nb.valid)
                            {
                                entrySeeds.Add(nb);
                            }
                        }
                    }
                }
            }

            for (int i = 0; i < entrySeeds.Count; i++)
            {
                Region seed = entrySeeds[i];
                if (hostileRegions.Contains(seed))
                {
                    continue;
                }

                RegionTraverser.BreadthFirstTraverse(
                    seed,
                    (Region from, Region to) => !IsClosedDoor(to),
                    (Region r) =>
                    {
                        hostileRegions.Add(r);
                        return false;
                    },
                    9999,
                    RegionType.Set_Passable);
            }

            // Every closed door touching any hostile-reachable region is an exterior boundary door.
            foreach (Region hr in hostileRegions)
            {
                foreach (Region nb in hr.Neighbors)
                {
                    if (nb != null && nb.valid && IsClosedDoor(nb))
                    {
                        exteriorDoorIds.Add(nb.door.thingIDNumber);
                    }
                }
            }

            var built = new MapShelterSnapshot(tick, hostileRegions, exteriorDoorIds, hostilePositions);
            combat.Shelter = built;
            return built;
        }

        private static bool RefreshAccess(BrainPawnState state, int tick)
        {
            bool eligible = Evaluate(state, tick, out MapShelterSnapshot shelter);
            if (eligible || state.ShelteredWorkActive)
                SetBlockedDoors(state, eligible ? shelter.ExteriorDoorIds : null);

            return eligible;
        }

        private static void SetBlockedDoors(BrainPawnState state, HashSet<int> doors)
        {
            if (doors != null && !state.ShelteredWorkActive)
            {
                // A pending combat order must stay stale even if the shelter is breached before it returns.
                state.PendingDecision = null;
                state.ClearIntent();
            }

            state.ShelteredWorkActive = doors != null;
            Pawn pawn = state.Pawn;
            int id = pawn.thingIDNumber;
            Dictionary<int, HashSet<int>> current = activeDoorBlocks;
            current.TryGetValue(id, out HashSet<int> previous);
            if (ReferenceEquals(previous, doors))
                return;

            if (doors == null && current.Count == 1)
            {
                activeDoorBlocks = EmptyActive;
            }
            else
            {
                var next = new Dictionary<int, HashSet<int>>(current);
                if (doors == null)
                    next.Remove(id);
                else
                    next[id] = doors;

                activeDoorBlocks = next;
            }

            // RimWorld caches both reachable and unreachable districts without our per-pawn door rules.
            if (previous == null || doors == null || !previous.SetEquals(doors))
                pawn.Map?.reachability.ClearCacheFor(pawn);
        }
    }
}

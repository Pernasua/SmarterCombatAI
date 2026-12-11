using System;
using System.Collections.Generic;
using RimWorld;
using Unity.Collections;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The decision's travel flood (rwsim world path_cost_flood, the context's travel): the cheapest path
    /// cost from the pawn's cell to every cell within <see cref="MaxCost"/>, by the moves and step costs
    /// of the game's path finder (Verse.PathFinderJob): a cardinal or diagonal step costs the pawn's
    /// rounded TicksPerMoveCardinal or TicksPerMoveDiagonal plus the entered cell's cost, which is
    /// PathFinderJob.IndexCost: the larger of the cell's path grid cost (with the avoid grid's 8 a
    /// point for a pawn that uses one) and the cost the game's PathGridDoorsBlockedJob gives its
    /// cell (a door's PathUtility.GetDoorCost, a cost provider's), plus 175 where that job finds a
    /// pawn that blocks this one. A step into a cell costing 10000 or more is impossible, and a
    /// diagonal step needs both cells beside it enterable and free of buildings. The traverse
    /// parameters are a Goto's: Danger.Deadly, ByPawn, no door or fence bashing. The flood has no
    /// destination, so pawns block as in a search to the start's own cell.
    /// </summary>
    /// <remarks>
    /// The game's PathGridJob adds terms the simulator's flood leaves out (terrain perceived costs,
    /// faction costs, fog, the lord's walk grid, an allowed area, danger); the flood follows the
    /// simulator there. Arrays are sized to the map once and reset only where the last flood wrote.
    /// </remarks>
    public sealed class TravelFlood : IDisposable
    {
        /// <summary>The flood's cap, about fifteen seconds of walking (rwsim env kTravelFloodMaxCost).</summary>
        public const int MaxCost = 900;

        private const int Impassable = 10000;
        private const int Unknown = int.MinValue;

        private static readonly IntVec3[] Steps =
        {
            new IntVec3(0, 0, 1), new IntVec3(0, 0, -1), new IntVec3(1, 0, 0), new IntVec3(-1, 0, 0),
            new IntVec3(1, 0, 1), new IntVec3(1, 0, -1), new IntVec3(-1, 0, -1), new IntVec3(-1, 0, 1),
        };

        private readonly int[] bucketHead = new int[MaxCost + 1];
        private Map map;
        private int sizeX;
        private int sizeZ;
        private int[] costs;
        private int[] enter;
        private bool[] corner;
        private int[] touched;
        private int touchedCount;
        private int[] dynamicTouched = new int[128];
        private int dynamicTouchedCount;
        private int[] queueIndex;
        private int[] queueNext;
        private int queueCount;
        private ushort[] providerCost;
        private bool[] blocked;
        private NativeArray<int> pathGrid;
        private NativeArray<byte>.ReadOnly avoidGrid;
        private bool useAvoidGrid;
        private Building[] edifices;

        /// <summary>The cell the last flood started from.</summary>
        public IntVec3 Start { get; private set; }

        /// <summary>The number of map cell indices touched by the last flood.</summary>
        public int TouchedCount => touchedCount;

        /// <summary>The i-th touched map cell index (CellIndices order).</summary>
        public int TouchedAt(int i) => touched[i];

        /// <summary>The cheapest path cost from the start to the cell, -1 where the flood did not reach it.</summary>
        public int Cost(IntVec3 cell)
        {
            if (costs == null || cell.x < 0 || cell.z < 0 || cell.x >= sizeX || cell.z >= sizeZ)
            {
                return -1;
            }

            return costs[cell.z * sizeX + cell.x];
        }

        /// <summary>The cost to the cell of a map index (CellIndices order: z times the map's width plus x), -1 where unreached.</summary>
        public int CostAt(int index) => costs != null ? costs[index] : -1;

        /// <summary>Forgets the last flood: every cell unreached (a pawn that cannot act floods nothing).</summary>
        public void Clear(Map onMap)
        {
            Reset(onMap);
            Start = IntVec3.Invalid;
        }

        /// <summary>Floods from the pawn's cell; an unspawned pawn's flood reaches nothing.</summary>
        public void Build(Pawn pawn)
        {
            Reset(pawn.MapHeld);
            if (!pawn.Spawned)
            {
                return;
            }

            Start = pawn.Position;
            TraverseParms parms = TraverseParms.For(pawn, Danger.Deadly, TraverseMode.ByPawn, canBashDoors: false, alwaysUseAvoidGrid: false, canBashFences: false);
            int cardinal = Mathf.RoundToInt(pawn.TicksPerMoveCardinal);
            int diagonal = Mathf.RoundToInt(pawn.TicksPerMoveDiagonal);
            pathGrid = map.pathing.For(parms).pathGrid.Grid_Unsafe;
            useAvoidGrid = false;
            if (!pawn.Downed && PawnUtility.TryGetAvoidGrid(pawn, out AvoidGrid avoid))
            {
                useAvoidGrid = true;
                avoidGrid = avoid.Grid;
            }

            edifices = map.edificeGrid.InnerArray;
            int minStep = Math.Max(1, Math.Min(cardinal, diagonal));
            int maxDist = MaxCost / minStep + 2;
            int minX = Math.Max(0, Start.x - maxDist);
            int maxX = Math.Min(sizeX - 1, Start.x + maxDist);
            int minZ = Math.Max(0, Start.z - maxDist);
            int maxZ = Math.Min(sizeZ - 1, Start.z + maxDist);
            FillDoorsAndBlocked(pawn, parms, minX, maxX, minZ, maxZ);

            int start = Start.z * sizeX + Start.x;
            Touch(start);
            costs[start] = 0;
            Enqueue(start, 0);
            for (int cost = 0; cost <= MaxCost; cost++)
            {
                int entry = bucketHead[cost];
                bucketHead[cost] = -1;
                while (entry >= 0)
                {
                    int index = queueIndex[entry];
                    entry = queueNext[entry];
                    if (costs[index] != cost)
                    {
                        // A stale entry: the cell was reached more cheaply after it was queued.
                        continue;
                    }

                    int x = index % sizeX;
                    int z = index / sizeX;
                    for (int k = 0; k < Steps.Length; k++)
                    {
                        int nx = x + Steps[k].x;
                        int nz = z + Steps[k].z;
                        if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ)
                        {
                            continue;
                        }

                        int next = nz * sizeX + nx;
                        int step = EnterCost(next);
                        if (step < 0)
                        {
                            continue;
                        }

                        bool isDiagonal = k >= 4;
                        if (isDiagonal && (!CornerOpen(nz * sizeX + x) || !CornerOpen(z * sizeX + nx)))
                        {
                            continue;
                        }

                        int nextCost = cost + step + (isDiagonal ? diagonal : cardinal);
                        if (nextCost > MaxCost || (costs[next] >= 0 && costs[next] <= nextCost))
                        {
                            continue;
                        }

                        costs[next] = nextCost;
                        Enqueue(next, nextCost);
                    }
                }
            }
        }

        public void Dispose()
        {
            map = null;
            costs = null;
            enter = null;
            corner = null;
            touched = null;
            providerCost = null;
            blocked = null;
            touchedCount = 0;
            dynamicTouchedCount = 0;
        }

        // The entered cell's cost (PathFinderJob.IndexCost), -1 for no entry. A cell is enterable when
        // its path grid cost and its door or provider cost are under 10000.
        private int EnterCost(int index)
        {
            int known = enter[index];
            if (known != Unknown)
            {
                return known;
            }

            Touch(index);
            int cost = pathGrid[index];
            ushort provider = providerCost[index];
            if (cost >= Impassable || provider == ushort.MaxValue)
            {
                cost = -1;
            }
            else
            {
                if (useAvoidGrid)
                {
                    cost += avoidGrid[index] * 8;
                }

                cost = Math.Max(cost, provider) + (blocked[index] ? 175 : 0);
                if (cost >= Impassable)
                {
                    cost = -1;
                }
            }

            enter[index] = cost;
            // PathFinderJob.Execute blocks diagonal corners only for full-fill buildings and
            // unbashable fences; partial cover (sandbags, barricades) does not block diagonals.
            Building edifice = edifices[index];
            bool blockedSide = edifice != null && (edifice.def.Fillage == FillCategory.Full || edifice.def.IsFence);
            corner[index] = cost >= 0 && !blockedSide;
            return cost;
        }

        // PathFinderJob's diagonal rule: the cell beside the step is enterable and holds no building.
        private bool CornerOpen(int index)
        {
            EnterCost(index);
            return corner[index];
        }

        // Matches Verse.PathGridDoorsBlockedJob.Execute within the flood's reachable bounding box,
        // avoiding full-map array clears and distant door/pawn scans on every decision.
        private void FillDoorsAndBlocked(Pawn pawn, TraverseParms parms, int minX, int maxX, int minZ, int maxZ)
        {
            PathFinderCostTuning tuning = PathFinderCostTuning.DefaultTuning;
            List<Thing> doors = map.listerThings.ThingsInGroup(ThingRequestGroup.Door);
            for (int i = 0; i < doors.Count; i++)
            {
                if (!(doors[i] is Building_Door door))
                {
                    continue;
                }

                CellRect rect = door.OccupiedRect();
                if (rect.maxX < minX || rect.minX > maxX || rect.maxZ < minZ || rect.minZ > maxZ)
                {
                    continue;
                }

                ushort cost = PathUtility.GetDoorCost(door, parms, pawn, tuning);
                if (cost == 0)
                {
                    continue;
                }

                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    if (z < 0 || z >= sizeZ)
                    {
                        continue;
                    }

                    int row = z * sizeX;
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        if (x < 0 || x >= sizeX)
                        {
                            continue;
                        }

                        int index = row + x;
                        providerCost[index] = cost;
                        TouchDynamic(index);
                    }
                }
            }

            List<Thing> costProviders = map.listerThings.ThingsInGroup(ThingRequestGroup.CostProvider);
            for (int i = 0; i < costProviders.Count; i++)
            {
                if (!(costProviders[i] is IPathFindCostProvider provider))
                {
                    continue;
                }

                CellRect rect = provider.GetOccupiedRect();
                if (rect.maxX < minX || rect.minX > maxX || rect.maxZ < minZ || rect.minZ > maxZ)
                {
                    continue;
                }

                ushort extra = provider.PathFindCostFor(pawn);
                if (extra == 0)
                {
                    continue;
                }

                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    if (z < 0 || z >= sizeZ)
                    {
                        continue;
                    }

                    int row = z * sizeX;
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        if (x < 0 || x >= sizeX)
                        {
                            continue;
                        }

                        int index = row + x;
                        providerCost[index] += extra;
                        TouchDynamic(index);
                    }
                }
            }

            if (!PawnUtility.ShouldCollideWithPawns(pawn))
            {
                return;
            }

            bool checkAllPawns = pawn.pather.BestPathHadPawnsInTheWayRecently();
            bool collideWithNonHostile = pawn.CurJob != null
                && (pawn.CurJob.collideWithPawns || pawn.CurJob.def.collideWithPawns
                    || (pawn.jobs?.curDriver != null && pawn.jobs.curDriver.collideWithPawns));
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other == pawn || other.Destroyed || other.Discarded || !other.Spawned)
                {
                    continue;
                }

                IntVec3 pos = other.Position;
                if (pos.x < minX || pos.x > maxX || pos.z < minZ || pos.z > maxZ)
                {
                    continue;
                }

                int index = pos.z * sizeX + pos.x;
                if (blocked[index])
                {
                    continue;
                }

                if (!checkAllPawns && (pos - Start).LengthManhattan > 32)
                {
                    continue;
                }

                if (!PawnUtility.ShouldCollideWithPawns(other))
                {
                    continue;
                }

                if (PawnUtility.PawnBlockedBy(pawn, other, collideOnlyWithStandingPawns: false, collideWithNonHostile, forPathFinder: true))
                {
                    blocked[index] = true;
                    TouchDynamic(index);
                }
            }
        }

        private void Reset(Map newMap)
        {
            if (newMap != map || costs == null || newMap == null)
            {
                Dispose();
                map = newMap;
                if (map == null)
                {
                    costs = null;
                    return;
                }

                sizeX = map.Size.x;
                sizeZ = map.Size.z;
                int cells = sizeX * sizeZ;
                costs = new int[cells];
                enter = new int[cells];
                corner = new bool[cells];
                touched = new int[cells];
                queueIndex = new int[cells];
                queueNext = new int[cells];
                for (int i = 0; i < cells; i++)
                {
                    costs[i] = -1;
                    enter[i] = Unknown;
                }

                providerCost = new ushort[cells];
                blocked = new bool[cells];
                touchedCount = 0;
                dynamicTouchedCount = 0;
            }

            for (int i = 0; i < touchedCount; i++)
            {
                int index = touched[i];
                costs[index] = -1;
                enter[index] = Unknown;
            }

            for (int i = 0; i < dynamicTouchedCount; i++)
            {
                int index = dynamicTouched[i];
                providerCost[index] = 0;
                blocked[index] = false;
            }

            touchedCount = 0;
            dynamicTouchedCount = 0;
            queueCount = 0;
            for (int i = 0; i < bucketHead.Length; i++)
            {
                bucketHead[i] = -1;
            }
        }

        private void TouchDynamic(int index)
        {
            if (dynamicTouchedCount == dynamicTouched.Length)
            {
                Array.Resize(ref dynamicTouched, dynamicTouched.Length * 2);
            }

            dynamicTouched[dynamicTouchedCount++] = index;
        }

        private void Touch(int index)
        {
            if (enter[index] == Unknown && costs[index] < 0)
            {
                touched[touchedCount++] = index;
            }
        }

        private void Enqueue(int index, int cost)
        {
            if (queueCount == queueIndex.Length)
            {
                Array.Resize(ref queueIndex, queueIndex.Length * 2);
                Array.Resize(ref queueNext, queueNext.Length * 2);
            }

            queueIndex[queueCount] = index;
            queueNext[queueCount] = bucketHead[cost];
            bucketHead[cost] = queueCount;
            queueCount++;
        }
    }
}

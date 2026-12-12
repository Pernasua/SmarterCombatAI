using System.Collections.Generic;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Lines of sight and cover from source cells (rwsim env/shared_work.hpp SightTable): whether a
    /// cell sees another (ShootLeanUtility.CellCanSeeCell) and the cover a cell has against a shot
    /// from the source (CoverUtility.CalculateOverallBlockChance of the cell as a target), computed
    /// on first ask and kept for every decision of the same tick on the same map. Both read only the
    /// map's edifices and doors, which a tick's decisions do not change.
    /// </summary>
    public sealed class SightCache
    {
        private const byte SeesKnown = 1;
        private const byte Sees = 2;
        private const byte CoverKnown = 4;
        private const int MaxEntries = 262144;

        internal static int GeometryVersion;

        internal static void InvalidateGeometry() => GeometryVersion++;

        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>(4096);
        private byte[] hasAdjacentCover;
        private Map map;
        private int geometryVersion = -1;
        private int sizeX;
        private int sizeZ;
        private long cells;

        /// <summary>Lookups, and the computations they caused, since the cache was made (for the cost readout).</summary>
        public long Lookups { get; private set; }

        public long Computed { get; private set; }

        /// <summary>Keeps cached sight/cover on the same map until cover, edifices, or doors change.</summary>
        public void Sync(Map current, int currentTick)
        {
            int ver = GeometryVersion;
            if (current == map && geometryVersion == ver && entries.Count < MaxEntries)
            {
                return;
            }

            bool rebuildCover = current != map || geometryVersion != ver || hasAdjacentCover == null;
            entries.Clear();
            map = current;
            geometryVersion = ver;
            sizeX = current.Size.x;
            sizeZ = current.Size.z;
            cells = current.cellIndices.NumGridCells;
            if (rebuildCover)
            {
                RebuildAdjacentCover(current);
            }
        }

        private void RebuildAdjacentCover(Map current)
        {
            int n = (int)cells;
            if (hasAdjacentCover == null || hasAdjacentCover.Length != n)
            {
                hasAdjacentCover = new byte[n];
            }
            else
            {
                System.Array.Clear(hasAdjacentCover, 0, n);
            }

            CoverGrid coverGrid = current.coverGrid;
            int w = sizeX;
            int h = sizeZ;
            for (int z = 0; z < h; z++)
            {
                int row = z * w;
                for (int x = 0; x < w; x++)
                {
                    if (coverGrid[row + x] == null)
                    {
                        continue;
                    }

                    int minNz = z > 0 ? z - 1 : 0;
                    int maxNz = z + 1 < h ? z + 1 : h - 1;
                    int minNx = x > 0 ? x - 1 : 0;
                    int maxNx = x + 1 < w ? x + 1 : w - 1;
                    for (int nz = minNz; nz <= maxNz; nz++)
                    {
                        int nRow = nz * w;
                        for (int nx = minNx; nx <= maxNx; nx++)
                        {
                            if (nx != x || nz != z)
                            {
                                hasAdjacentCover[nRow + nx] = 1;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>ShootLeanUtility.CellCanSeeCell(source, to).</summary>
        public bool SeesFrom(IntVec3 source, IntVec3 to)
        {
            Lookups++;
            if (!source.InBounds(map) || !to.InBounds(map))
            {
                Computed++;
                return ShootLeanUtility.CellCanSeeCell(source, to, map);
            }

            long key = Key(source, to);
            entries.TryGetValue(key, out Entry entry);
            if ((entry.Flags & SeesKnown) == 0)
            {
                Computed++;
                entry.Flags |= SeesKnown;
                if (FastCellCanSeeCell(source, to, map))
                {
                    entry.Flags |= Sees;
                }

                entries[key] = entry;
            }

            return (entry.Flags & Sees) != 0;
        }

        // Exact equivalent of ShootLeanUtility.CellCanSeeCell(source, dest, map): checks direct
        // LineOfSight first (skipping LeanShootingSourcesFromTo and RimWorld's repeated-LOS loop
        // on clear sightlines), falling back to ShootLeanUtility.CellCanSeeCell only when blocked.
        private static bool FastCellCanSeeCell(IntVec3 source, IntVec3 dest, Map map)
        {
            if (!source.CanBeSeenOver(map) || !dest.CanBeSeenOver(map))
            {
                return false;
            }

            if (GenSight.LineOfSight(source, dest, map, skipFirstCell: true))
            {
                return true;
            }

            return ShootLeanUtility.CellCanSeeCell(source, dest, map);
        }

        /// <summary>CoverUtility.CalculateOverallBlockChance(to as a cell target, source).</summary>
        public float CoverFrom(IntVec3 source, IntVec3 to)
        {
            Lookups++;
            if (!source.InBounds(map) || !to.InBounds(map))
            {
                Computed++;
                return CoverUtility.CalculateOverallBlockChance(to, source, map);
            }

            int toIdx = to.z * sizeX + to.x;
            if (hasAdjacentCover != null && hasAdjacentCover[toIdx] == 0)
            {
                return 0f;
            }

            long key = (long)(source.z * sizeX + source.x) * cells + toIdx;
            entries.TryGetValue(key, out Entry entry);
            if ((entry.Flags & CoverKnown) == 0)
            {
                Computed++;
                entry.Flags |= CoverKnown;
                entry.Cover = CoverUtility.CalculateOverallBlockChance(to, source, map);
                entries[key] = entry;
            }

            return entry.Cover;
        }

        /// <summary>The cover a threat at the source leaves the cell: its block chance where the source sees the cell, else full (1).</summary>
        public float ThreatCover(IntVec3 source, IntVec3 to) => SeesFrom(source, to) ? CoverFrom(source, to) : 1f;

        private long Key(IntVec3 source, IntVec3 to) =>
            map.cellIndices.CellToIndex(source) * cells + map.cellIndices.CellToIndex(to);

        private struct Entry
        {
            public byte Flags;
            public float Cover;
        }
    }
}

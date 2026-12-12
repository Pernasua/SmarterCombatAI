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
        private const int MaxEntries = 32768;

        internal static int GeometryVersion;

        internal static void InvalidateGeometry() => GeometryVersion++;

        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        private Map map;
        private int geometryVersion = -1;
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

            entries.Clear();
            map = current;
            geometryVersion = ver;
            cells = current.cellIndices.NumGridCells;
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
                if (ShootLeanUtility.CellCanSeeCell(source, to, map))
                {
                    entry.Flags |= Sees;
                }

                entries[key] = entry;
            }

            return (entry.Flags & Sees) != 0;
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

            long key = Key(source, to);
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

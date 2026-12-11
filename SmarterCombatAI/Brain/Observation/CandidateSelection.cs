using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The generators that propose candidate cells, the destinations a Move may choose (rwsim
    /// env/candidates.hpp Generator), in the bit order of the schema's candidate_generators.
    /// </summary>
    public enum CandidateGenerator : byte
    {
        Current,
        Cover,
        FiringLine,
        Peek,
        Kite,
        Support,
        Crossfire,
        Breach,
        Retreat,
        Guard,
        Objective,
        Random,
    }

    /// <summary>The candidate generators' constants (rwsim env/candidates.hpp and candidates.cpp).</summary>
    public static class CandidateGenerators
    {
        public const int Count = 12;

        /// <summary>The standing enemies candidate features are scored against, the first in row order (kCandidateThreats).</summary>
        public const int Threats = 4;

        /// <summary>The generators scan cells within this distance of the pawn (kCandidateRadius); Objective and Random take any reached cell.</summary>
        public const float Radius = 12f;

        /// <summary>Ranked cells kept per generator: enough to step past cells other generators took first (kRankedPerGenerator).</summary>
        public const int RankedPerGenerator = 8;

        /// <summary>The schema's candidate_generators labels, in bit order.</summary>
        public static readonly string[] Labels =
        {
            "current", "cover", "firing_line", "peek", "kite", "support", "crossfire", "breach", "retreat", "guard", "objective",
            "random",
        };

        // How many rows each generator may add (kQuota); Current's one row is row 0.
        private static readonly int[] Quotas = { 1, 4, 4, 3, 3, 2, 2, 3, 3, 2, 2, 3 };

        public static int Quota(CandidateGenerator generator) => Quotas[(int)generator];

        public static ushort Bit(CandidateGenerator generator) => (ushort)(1u << (int)generator);
    }

    /// <summary>One candidate row as the selection gives it: the pool cell and the generators that proposed it.</summary>
    public struct CandidatePick
    {
        /// <summary>The cell's index in the generators' pool; -1 for the current cell when the pool lacks it.</summary>
        public int Pool;

        /// <summary>The generator whose proposal made the row.</summary>
        public CandidateGenerator Generator;

        /// <summary>Every generator that proposed the cell (<see cref="CandidateGenerators.Bit"/>).</summary>
        public ushort Generators;
    }

    /// <summary>
    /// A generator's best pool cells (rwsim candidates.cpp Generation::rank): the
    /// <see cref="CandidateGenerators.RankedPerGenerator"/> highest scores, ties to the shorter
    /// travel, then to the earlier pool cell, so the order is total and equals the first cells of a
    /// full sort. Fixed arrays, reused.
    /// </summary>
    public sealed class RankedCells
    {
        private readonly float[] scores;
        private readonly int[] travels;
        private readonly int[] pools;

        public RankedCells(int capacity = CandidateGenerators.RankedPerGenerator)
        {
            scores = new float[capacity];
            travels = new int[capacity];
            pools = new int[capacity];
        }

        public int Count { get; private set; }

        /// <summary>The pool index of the rank-th best cell.</summary>
        public int this[int rank] => pools[rank];

        public void Clear() => Count = 0;

        /// <summary>Offers a scored pool cell; it is kept when it ranks among the best.</summary>
        public void Offer(float score, int travel, int pool)
        {
            int at = Count;
            while (at > 0 && Before(score, travel, pool, at - 1))
            {
                at--;
            }

            if (at >= scores.Length)
            {
                return;
            }

            int last = Math.Min(Count, scores.Length - 1);
            for (int i = last; i > at; i--)
            {
                scores[i] = scores[i - 1];
                travels[i] = travels[i - 1];
                pools[i] = pools[i - 1];
            }

            scores[at] = score;
            travels[at] = travel;
            pools[at] = pool;
            if (Count < scores.Length)
            {
                Count++;
            }
        }

        /// <summary>Copies the ranked pool indices, best first, into the list.</summary>
        public void CopyTo(List<int> list)
        {
            list.Clear();
            for (int i = 0; i < Count; i++)
            {
                list.Add(pools[i]);
            }
        }

        private bool Before(float score, int travel, int pool, int rank)
        {
            if (score != scores[rank])
            {
                return score > scores[rank];
            }

            return travel != travels[rank] ? travel < travels[rank] : pool < pools[rank];
        }
    }

    /// <summary>A score on a pool cell, for the generators that rank by score and pool order alone (Breach's kinds).</summary>
    public struct ScoredPool
    {
        public float Score;
        public int Pool;

        public ScoredPool(float score, int pool)
        {
            Score = score;
            Pool = pool;
        }
    }

    /// <summary>
    /// The candidate rows from the generators' ranked lists (rwsim candidates.cpp Generation::select
    /// and breach): rounds over the generators in order, each taking its next cell not yet a row
    /// while under its quota; a cell another generator already made a row gains the generator's bit.
    /// </summary>
    public static class CandidateSelection
    {
        private static readonly ScoredPoolOrder Order = new ScoredPoolOrder();

        /// <summary>
        /// Appends rows to <paramref name="rows"/>, which holds row 0 (the current cell), until it
        /// holds <paramref name="cap"/> rows (clamped to 1 and the schema's 32) or no generator has
        /// a cell left. <paramref name="ranked"/>[g] lists generator g's pool cells, best first;
        /// <paramref name="next"/> and <paramref name="taken"/> are scratch arrays of
        /// <see cref="CandidateGenerators.Count"/> entries.
        /// </summary>
        public static void Select(IReadOnlyList<List<int>> ranked, int cap, int maxRows, List<CandidatePick> rows, int[] next,
            int[] taken, int retreatPool = -1)
        {
            cap = Math.Max(1, Math.Min(cap, maxRows));
            Array.Clear(next, 0, next.Length);
            Array.Clear(taken, 0, taken.Length);
            if (retreatPool >= 0 && rows.Count < cap)
            {
                var retreat = CandidateGenerator.Retreat;
                rows.Add(new CandidatePick { Pool = retreatPool, Generator = retreat, Generators = CandidateGenerators.Bit(retreat) });
                taken[(int)retreat] = 1;
            }
            while (rows.Count < cap)
            {
                bool any = false;
                for (int g = 1; g < CandidateGenerators.Count && rows.Count < cap; g++)
                {
                    var generator = (CandidateGenerator)g;
                    if (taken[g] >= CandidateGenerators.Quota(generator))
                    {
                        continue;
                    }

                    List<int> list = ranked[g];
                    while (next[g] < list.Count)
                    {
                        int pool = list[next[g]++];
                        int row = RowOf(rows, pool);
                        if (row >= 0)
                        {
                            CandidatePick existing = rows[row];
                            existing.Generators |= CandidateGenerators.Bit(generator);
                            rows[row] = existing;
                            continue;
                        }

                        rows.Add(new CandidatePick { Pool = pool, Generator = generator, Generators = CandidateGenerators.Bit(generator) });
                        taken[g]++;
                        any = true;
                        break;
                    }
                }

                if (!any)
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Breach's list from its three kinds (beside a breach, a hostile turret's blind spot, a
        /// friendly turret's arc): each kind sorted by score, high first, then pool order; then
        /// round robin over the kinds, rank by rank, each pool cell once, until the list holds
        /// <see cref="CandidateGenerators.RankedPerGenerator"/> cells or more (a round adds up to one
        /// cell per kind) or every kind is spent. The kinds are sorted in place.
        /// </summary>
        public static void BreachRoundRobin(List<ScoredPool>[] kinds, List<int> list)
        {
            list.Clear();
            foreach (List<ScoredPool> kind in kinds)
            {
                kind.Sort(Order);
            }

            for (int rank = 0; list.Count < CandidateGenerators.RankedPerGenerator; rank++)
            {
                bool any = false;
                foreach (List<ScoredPool> kind in kinds)
                {
                    if (rank >= kind.Count)
                    {
                        continue;
                    }

                    any = true;
                    int pool = kind[rank].Pool;
                    if (!list.Contains(pool))
                    {
                        list.Add(pool);
                    }
                }

                if (!any)
                {
                    break;
                }
            }
        }

        private static int RowOf(List<CandidatePick> rows, int pool)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Pool == pool && pool >= 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private sealed class ScoredPoolOrder : IComparer<ScoredPool>
        {
            public int Compare(ScoredPool a, ScoredPool b)
            {
                if (a.Score != b.Score)
                {
                    return a.Score > b.Score ? -1 : 1;
                }

                return a.Pool.CompareTo(b.Pool);
            }
        }
    }
}

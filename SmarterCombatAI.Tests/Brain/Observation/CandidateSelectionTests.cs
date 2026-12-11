using System.Collections.Generic;
using System.Linq;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class CandidateSelectionTests
    {
        [Fact]
        public void BreathableRetreatKeepsASlotUnderASmallTierCap()
        {
            List<List<int>> ranked = Lists();
            ranked[(int)CandidateGenerator.Cover].Add(12);
            var rows = new List<CandidatePick> { Current() };
            CandidateSelection.Select(ranked, 2, 32, rows, new int[12], new int[12], retreatPool: 70);
            Assert.Equal(new[] { -1, 70 }, rows.Select(r => r.Pool));
            Assert.Equal(CandidateGenerator.Retreat, rows[1].Generator);
        }

        [Fact]
        public void RankedCellsKeepTheBestEightByScoreThenTravelThenPoolOrder()
        {
            var ranked = new RankedCells();
            // Pool cells 0 to 11 with scores and travels; the sim's order: score high first, then
            // travel low, then the earlier pool cell.
            float[] scores = { 1f, 3f, 3f, 2f, 5f, 3f, 0.5f, 4f, 2f, 3f, 1f, 6f };
            int[] travels = { 10, 30, 20, 10, 50, 20, 10, 40, 5, 20, 1, 60 };
            for (int pool = 0; pool < scores.Length; pool++)
            {
                ranked.Offer(scores[pool], travels[pool], pool);
            }

            var kept = new List<int>();
            ranked.CopyTo(kept);
            int[] expected = Enumerable.Range(0, scores.Length)
                .OrderByDescending(p => scores[p]).ThenBy(p => travels[p]).ThenBy(p => p)
                .Take(8).ToArray();
            Assert.Equal(expected, kept);
            Assert.Equal(new[] { 11, 4, 7, 2, 5, 9, 1, 8 }, kept);
        }

        [Fact]
        public void RowsTakeEachGeneratorsNextCellRoundByRoundUnderItsQuota()
        {
            List<List<int>> ranked = Lists();
            ranked[(int)CandidateGenerator.Cover].AddRange(new[] { 10, 11, 12, 13, 14, 15 });
            ranked[(int)CandidateGenerator.FiringLine].AddRange(new[] { 20, 21 });
            ranked[(int)CandidateGenerator.Random].AddRange(new[] { 30, 31, 32, 33, 34 });
            var rows = new List<CandidatePick> { Current() };

            CandidateSelection.Select(ranked, 32, 32, rows, new int[12], new int[12]);

            // Round 1: cover, firing line, random; round 2 the same; then cover twice more (quota 4)
            // and random once more (quota 3).
            Assert.Equal(new[] { -1, 10, 20, 30, 11, 21, 31, 12, 32, 13 }, rows.Select(r => r.Pool));
            Assert.Equal(CandidateGenerator.Random, rows[3].Generator);
            Assert.Equal(CandidateGenerators.Bit(CandidateGenerator.Random), rows[3].Generators);
        }

        [Fact]
        public void ACellTwoGeneratorsProposeIsOneRowWithBothBitsAndTheSecondTakesItsNextCell()
        {
            List<List<int>> ranked = Lists();
            ranked[(int)CandidateGenerator.Cover].AddRange(new[] { 10, 11 });
            ranked[(int)CandidateGenerator.Peek].AddRange(new[] { 10, 40 });
            var rows = new List<CandidatePick> { Current() };

            CandidateSelection.Select(ranked, 32, 32, rows, new int[12], new int[12]);

            Assert.Equal(new[] { -1, 10, 40, 11 }, rows.Select(r => r.Pool));
            Assert.Equal(CandidateGenerator.Cover, rows[1].Generator);
            Assert.Equal(CandidateGenerators.Bit(CandidateGenerator.Cover) | CandidateGenerators.Bit(CandidateGenerator.Peek),
                rows[1].Generators);
            Assert.Equal(CandidateGenerator.Peek, rows[2].Generator);
        }

        [Fact]
        public void TheTiersCapCountsTheCurrentCellAndAGeneratorStopsAtItsQuota()
        {
            List<List<int>> ranked = Lists();
            for (int g = 1; g < CandidateGenerators.Count; g++)
            {
                ranked[g].AddRange(Enumerable.Range(g * 100, 8));
            }

            var rows = new List<CandidatePick> { Current() };
            CandidateSelection.Select(ranked, 3, 32, rows, new int[12], new int[12]);
            Assert.Equal(new[] { -1, 100, 200 }, rows.Select(r => r.Pool));

            rows = new List<CandidatePick> { Current() };
            CandidateSelection.Select(ranked, 99, 32, rows, new int[12], new int[12]);
            // The quotas sum to 31 after the current cell: every generator fills its quota.
            Assert.Equal(32, rows.Count);
            for (int g = 1; g < CandidateGenerators.Count; g++)
            {
                Assert.Equal(CandidateGenerators.Quota((CandidateGenerator)g), rows.Count(r => r.Generator == (CandidateGenerator)g));
            }

            rows = new List<CandidatePick> { Current() };
            CandidateSelection.Select(ranked, 0, 32, rows, new int[12], new int[12]);
            Assert.Single(rows);
        }

        [Fact]
        public void BreachTakesItsKindsRankByRankEachCellOnceAndMayPassEight()
        {
            var kinds = new[]
            {
                new List<ScoredPool> { new ScoredPool(-5f, 1), new ScoredPool(-2f, 2), new ScoredPool(-2f, 0), new ScoredPool(-9f, 3) },
                new List<ScoredPool> { new ScoredPool(-1f, 7), new ScoredPool(-1f, 7), new ScoredPool(-3f, 2), new ScoredPool(-4f, 8) },
                new List<ScoredPool> { new ScoredPool(0.9f, 9), new ScoredPool(0.5f, 10), new ScoredPool(1f, 11), new ScoredPool(0f, 12) },
            };
            var list = new List<int>();

            CandidateSelection.BreachRoundRobin(kinds, list);

            // Sorted kinds: [0, 2, 1, 3], [7, 7, 2, 8], [11, 9, 10, 12]; rank 0 gives 0, 7, 11; rank 1
            // gives 2 (7 again is skipped), 9; rank 2 gives 1 (2 again is skipped), 10; rank 3 gives
            // 3, 8, 12: ten cells, since the list was under eight when the round began.
            Assert.Equal(new[] { 0, 7, 11, 2, 9, 1, 10, 3, 8, 12 }, list);
        }

        private static CandidatePick Current() =>
            new CandidatePick { Pool = -1, Generator = CandidateGenerator.Current, Generators = CandidateGenerators.Bit(CandidateGenerator.Current) };

        private static List<List<int>> Lists() => Enumerable.Range(0, CandidateGenerators.Count).Select(_ => new List<int>()).ToList();
    }
}

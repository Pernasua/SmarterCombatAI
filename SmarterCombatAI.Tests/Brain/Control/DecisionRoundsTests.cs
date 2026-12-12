using System.Collections.Generic;
using System.Linq;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public sealed class DecisionRoundsTests
    {
        [Fact]
        public void AGroupThatStartsTogetherGetsATurnBeforeRepeats()
        {
            var rounds = new DecisionRounds<int>();
            var clocks = Enumerable.Range(0, 128).Select(_ => new DecisionClock()).ToArray();
            var seen = new HashSet<int>();
            var random = new SeededRandom(42);

            for (int tick = 0; tick < 64; tick++)
            {
                rounds.BeginTick(tick);
                for (int i = 0; i < clocks.Length; i++)
                {
                    rounds.Offer(1, i, clocks[i], 30, _ => true);
                }

                rounds.Shuffle(random);
                int count = 0;
                while (rounds.TakeRound())
                {
                    int pawn = Assert.Single(rounds.Current);
                    Assert.True(seen.Add(pawn));
                    clocks[pawn].Decided(tick);
                    clocks[pawn].Notify(tick, 1);
                    count++;
                }
                Assert.Equal(2, count);
            }
            Assert.Equal(128, seen.Count);
        }

        [Fact]
        public void TeamsRotateWhenThereAreMoreTeamsThanSlots()
        {
            var rounds = new DecisionRounds<int>();
            var random = new SeededRandom(7);
            for (int tick = 0; tick < 3; tick++)
            {
                rounds.BeginTick(tick);
                for (int team = 0; team < 3; team++)
                {
                    rounds.Offer(team, team, new DecisionClock(), 30, _ => true);
                }
                rounds.Shuffle(random);
                Assert.True(rounds.TakeRound());
                Assert.Equal(new[] { tick * 2 % 3, (tick * 2 + 1) % 3 }, rounds.Current);
                Assert.False(rounds.TakeRound());
            }
        }

        [Fact]
        public void OnlyEligiblePawnsAreConsideredAndWaitingDoesNotConsumeAnEvent()
        {
            var rounds = new DecisionRounds<int>();
            var clock = new DecisionClock();
            clock.Decided(0);
            clock.Notify(1, 4);
            rounds.BeginTick(4);
            rounds.Offer(1, 10, clock, 30, _ => true);
            Assert.False(rounds.TakeRound());
            rounds.BeginTick(5);
            rounds.Offer(1, 10, clock, 30, _ => true);
            rounds.BeginTick(6);
            rounds.Offer(1, 10, clock, 30, _ => false);
            Assert.False(rounds.TakeRound());
            Assert.Equal(1, clock.PendingEvents);
            rounds.BeginTick(7);
            rounds.Offer(1, 10, clock, 30, _ => true);
            Assert.True(rounds.TakeRound());
            Assert.Equal(10, Assert.Single(rounds.Current));
            Assert.Equal(1, clock.Decided(7));
        }
    }
}

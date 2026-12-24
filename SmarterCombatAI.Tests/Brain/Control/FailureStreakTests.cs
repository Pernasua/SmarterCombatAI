using System;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public sealed class FailureStreakTests
    {
        [Fact]
        public void OnlyRepeatsInTheSameStageAndFailureStreakAreSuppressed()
        {
            var pawn = new FailureStreak();
            Assert.True(pawn.First("prepare", new InvalidOperationException()));
            Assert.False(pawn.First("prepare", new InvalidOperationException()));
            Assert.True(pawn.First("decide", new InvalidOperationException()));
            Assert.True(pawn.First("decide", new ArgumentException()));
            Assert.False(pawn.First("prepare", new InvalidOperationException()));

            pawn.Reset();
            Assert.True(pawn.First("prepare", new InvalidOperationException()));
        }

        [Fact]
        public void PawnsReportTheSameFailureIndependently()
        {
            var first = new FailureStreak();
            var second = new FailureStreak();
            Assert.True(first.First("Move", new ArgumentException()));
            Assert.True(second.First("Move", new ArgumentException()));
            second.Reset();
            Assert.False(first.First("Move", new ArgumentException()));
        }
    }
}

using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoVerdictTests
    {
        [Fact]
        public void AMatchIsLiveWhileBothSidesStandAndTheClockRuns()
        {
            Assert.Null(DemoVerdict.Outcome(3, 2, timeUp: false));
        }

        [Fact]
        public void TheSideLeftStandingWins()
        {
            Assert.Equal(DemoOutcome.AttackersWin, DemoVerdict.Outcome(2, 0, timeUp: false));
            Assert.Equal(DemoOutcome.DefendersWin, DemoVerdict.Outcome(0, 4, timeUp: false));
            Assert.Equal(DemoOutcome.Draw, DemoVerdict.Outcome(0, 0, timeUp: false));
        }

        [Fact]
        public void AWipeoutOnTheLastTickStillCountsOverTheClock()
        {
            Assert.Equal(DemoOutcome.AttackersWin, DemoVerdict.Outcome(1, 0, timeUp: true));
            Assert.Equal(DemoOutcome.TimeLimit, DemoVerdict.Outcome(1, 1, timeUp: true));
        }

        [Fact]
        public void TheMatchEndsWhenAllRemainingFightersOnASideRetreat()
        {
            Assert.Null(DemoVerdict.Outcome(3, 2, timeUp: false, attackersRetreating: 2));
            Assert.Equal(DemoOutcome.AttackersRetreated, DemoVerdict.Outcome(3, 2, timeUp: false, attackersRetreating: 3));
            Assert.Equal(DemoOutcome.DefendersRetreated, DemoVerdict.Outcome(3, 2, timeUp: false, defendersRetreating: 2));
            Assert.Equal(DemoOutcome.Draw, DemoVerdict.Outcome(3, 2, timeUp: false, attackersRetreating: 3, defendersRetreating: 2));
            Assert.Equal(BrainResult.Won, DemoVerdict.Brain(DemoOutcome.AttackersRetreated, brainAttacks: false, brainDefends: true));
        }

        [Fact]
        public void TheBrainWinsOrLosesOnlyWhenItRanOneSideOfADecidedMatch()
        {
            Assert.Equal(BrainResult.Won, DemoVerdict.Brain(DemoOutcome.AttackersWin, brainAttacks: true, brainDefends: false));
            Assert.Equal(BrainResult.Lost, DemoVerdict.Brain(DemoOutcome.AttackersWin, brainAttacks: false, brainDefends: true));
            Assert.Equal(BrainResult.Won, DemoVerdict.Brain(DemoOutcome.DefendersWin, brainAttacks: false, brainDefends: true));
            Assert.Equal(BrainResult.Lost, DemoVerdict.Brain(DemoOutcome.DefendersWin, brainAttacks: true, brainDefends: false));
            Assert.Equal(BrainResult.None, DemoVerdict.Brain(DemoOutcome.AttackersWin, brainAttacks: true, brainDefends: true));
            Assert.Equal(BrainResult.None, DemoVerdict.Brain(DemoOutcome.Draw, brainAttacks: true, brainDefends: false));
            Assert.Equal(BrainResult.None, DemoVerdict.Brain(DemoOutcome.TimeLimit, brainAttacks: false, brainDefends: true));
            Assert.Equal(BrainResult.None, DemoVerdict.Brain(DemoOutcome.Stopped, brainAttacks: true, brainDefends: false));
        }
    }
}

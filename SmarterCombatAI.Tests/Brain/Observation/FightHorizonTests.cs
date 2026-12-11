using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class FightHorizonTests
    {
        // The defaults: raid horizon 40000, skirmish 10800, clock cap 12000 (rw_train's longest episodes).
        [Theory]
        [InlineData(0, 40000, 0, 40000)]
        [InlineData(5000, 40000, 5000, 35000)]
        [InlineData(12000, 40000, 12000, 28000)]
        [InlineData(90000, 40000, 12000, 28000)]
        [InlineData(10799, 10800, 10799, 1)]
        [InlineData(20000, 10800, 10799, 1)]
        [InlineData(-5, 10800, 0, 10800)]
        public void TheClockStopsWhereTrainingsEpisodesEnded(int elapsed, int horizon, int shown, int left)
        {
            int shownElapsed = FightHorizon.ShownElapsed(elapsed, 12000, horizon);

            Assert.Equal(shown, shownElapsed);
            Assert.Equal(left, FightHorizon.TicksLeft(shownElapsed, horizon));
        }

        [Fact]
        public void TheSeatIsTheOneTrainingPairedWithTheRole()
        {
            Assert.Equal(2, FightHorizon.SeatIndex(TeamRole.Defender));
            Assert.Equal(0, FightHorizon.SeatIndex(TeamRole.Attacker));
            Assert.Equal(0, FightHorizon.SeatIndex(TeamRole.Skirmisher));
        }

        [Fact]
        public void TheDefaultDialsAreTheTrainersLibraryDials()
        {
            RewardDials defender = RewardDials.TrainerDefault(TeamRole.Defender);
            RewardDials attacker = RewardDials.TrainerDefault(TeamRole.Attacker);
            RewardDials skirmisher = RewardDials.TrainerDefault(TeamRole.Skirmisher);

            Assert.Equal(new[] { 0.50f, 0.25f, 0f }, new[] { defender.ValueOfLives, defender.BaseProtectionWeight, defender.SpiteWeight });
            Assert.Equal(new[] { 0.08f, 0f, 0.30f }, new[] { attacker.ValueOfLives, attacker.BaseProtectionWeight, attacker.SpiteWeight });
            Assert.Equal(new[] { 0.08f, 0f, 0f }, new[] { skirmisher.ValueOfLives, skirmisher.BaseProtectionWeight, skirmisher.SpiteWeight });
        }
    }
}

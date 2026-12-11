using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public class PawnTierTests
    {
        [Fact]
        public void AMechanoidUsesUnshackledEvenOnLowWithACustomFloor()
        {
            TierSettings mech = TierSettings.ForPawn(TierChoice.Low, 0.3f, 90, true, true, 0f);
            Assert.Same(TierSettings.Unshackled, mech);
            Assert.Equal(0f, mech.Temperature);
            Assert.Equal(0f, mech.ExecutionNoise);
            Assert.Equal(0, mech.ReactionTicks);
            Assert.Equal(30, mech.DecisionFloorTicks);
        }

        [Fact]
        public void TheSameTierGivesAFasterMorePreciseDecisionToAVeteran()
        {
            TierSettings rookie = TierSettings.ForPawn(TierChoice.Low, 0.3f, 30, false, true, 2 / 20f);
            TierSettings trained = TierSettings.ForPawn(TierChoice.Low, 0.3f, 30, false, true, 8 / 20f);
            TierSettings veteran = TierSettings.ForPawn(TierChoice.Low, 0.3f, 30, false, true, 16 / 20f);
            Assert.Same(TierSettings.Low, trained);
            Assert.True(rookie.ExecutionNoise > trained.ExecutionNoise);
            Assert.True(trained.ExecutionNoise > veteran.ExecutionNoise);
            Assert.True(rookie.Temperature > trained.Temperature);
            Assert.True(trained.Temperature > veteran.Temperature);
            Assert.True(rookie.ReactionTicks > trained.ReactionTicks);
            Assert.True(trained.ReactionTicks > veteran.ReactionTicks);

            var clock = new DecisionClock();
            clock.Decided(100);
            Assert.True(clock.Due(130, veteran.DecisionFloorTicks));
            Assert.False(clock.Due(130, rookie.DecisionFloorTicks));
        }

        [Fact]
        public void UnshackledAndTheScalingToggleBypassProficiency()
        {
            Assert.Same(TierSettings.Unshackled, TierSettings.ForPawn(TierChoice.Unshackled, 0.3f, 90, false, true, 0f));
            TierSettings disabled = TierSettings.ForPawn(TierChoice.High, 1f, 90, false, false, 0f);
            Assert.Equal(90, disabled.DecisionFloorTicks);
            Assert.Equal(TierSettings.High.ExecutionNoise, disabled.ExecutionNoise);
            Assert.Equal(0f, disabled.Temperature);
        }
    }
}

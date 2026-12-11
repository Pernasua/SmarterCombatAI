using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public sealed class ThinkTreePlacementTests
    {
        [Fact]
        public void IndependentRaceTreeKeepsEmergencyNodesAheadOfTheCombatHook()
        {
            Assert.Equal(2, ThinkTreePlacement.AfterEmergencies(new[]
            {
                "AlienConditionalMentalState", "JobGiver_FleeDanger", "ThinkNode_ConditionalDrafted", "AlienWork",
            }));
            Assert.Equal(1, ThinkTreePlacement.AfterEmergencies(new[] { "AlienConditionalBurning", "AlienWork" }));
        }
    }
}

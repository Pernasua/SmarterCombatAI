using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public sealed class RaceObservationRulesTests
    {
        [Fact]
        public void ArtificialHumanlikeHasNoOrganicPainOrBleedingAndIsImmuneToVacuum()
        {
            Assert.True(RaceObservationRules.ImmuneToVacuum(mechanoid: false, flesh: false));
            Assert.Equal(0f, RaceObservationRules.OrganicHealthValue(flesh: false, value: 0.74f));
            Assert.False(RaceObservationRules.ImmuneToVacuum(mechanoid: false, flesh: true));
            Assert.Equal(0.74f, RaceObservationRules.OrganicHealthValue(flesh: true, value: 0.74f));
        }

        [Theory]
        [InlineData(0.2f)]
        [InlineData(4.5f)]
        public void BodySizeKeepsFiniteValuesOutsideVanillaRange(float input)
        {
            Assert.Equal(input, RaceObservationRules.BodySize(input));
            Assert.Equal(0f, RaceObservationRules.BodySize(float.NaN));
        }
    }
}

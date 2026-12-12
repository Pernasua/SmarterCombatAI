using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class CeArmorProfileTests
    {
        [Fact]
        public void EachOpponentIsEvaluatedAgainstIndividualPartsBeforeAveraging()
        {
            var armor = new CeArmorProfile();
            armor.Add(0.3f, sharp: 12f, blunt: 8f, heat: 2f);
            armor.Add(0.1f, sharp: 0f, blunt: 4f, heat: 0f);

            Assert.Equal(9f, armor.Sharp, 5);
            Assert.Equal(7f, armor.Blunt, 5);
            Assert.Equal(1.5f, armor.Heat, 5);

            var first = armor.DamageShares(new CePenetration(6f, 8f));
            Assert.Equal(0.25f, first.Sharp, 5);
            Assert.Equal(0.125f, first.Blunt, 5);

            var second = armor.DamageShares(new CePenetration(24f, 14f));
            Assert.Equal(0.625f, second.Sharp, 5);
            Assert.Equal(0.5f, second.Blunt, 5);
        }

        [Fact]
        public void RefreshDropsPreviousRatingsAndHandlesMissingCoverage()
        {
            var armor = new CeArmorProfile();
            armor.Add(1f, 12f, 10f, 4f);
            armor.Clear();

            Assert.Equal(0f, armor.Sharp);
            Assert.Equal(0f, armor.Blunt);
            Assert.Equal(0f, armor.Heat);
            Assert.Equal((1f, 1f), armor.DamageShares(default));

            armor.Add(0.2f, 1f, 1f, 1f);
            Assert.Equal((0f, 1f), armor.DamageShares(default));
            Assert.Equal(1f, armor.Heat);
        }
    }
}

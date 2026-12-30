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
            Assert.Equal(1f, armor.HitDamageShare(CeArmorCategory.Sharp, 0f));

            armor.Add(0.2f, 1f, 1f, 1f);
            Assert.Equal((0f, 1f), armor.DamageShares(default));
            Assert.Equal(1f, armor.Heat);
        }

        [Fact]
        public void HitDamageShareModelsSharpDeflectionBleedThroughBluntAndAmbientHeat()
        {
            var single = new CeArmorProfile();
            single.Add(1f, sharp: 10f, blunt: 12f, heat: 0.65f);

            // Sharp: deflected when rating > AP, linear bleed-through above rating.
            Assert.Equal(0f, single.HitDamageShare(CeArmorCategory.Sharp, 9.9f), 5);
            Assert.Equal(0f, single.HitDamageShare(CeArmorCategory.Sharp, 10f), 5);
            Assert.Equal(0.5f, single.HitDamageShare(CeArmorCategory.Sharp, 20f), 5);

            // Blunt: linear reduction clamped to [0, 1]; zero AP passes 1.0 per rwsim ce_damage_share.
            Assert.Equal(0f, single.HitDamageShare(CeArmorCategory.Blunt, 6f), 5);
            Assert.Equal(0.25f, single.HitDamageShare(CeArmorCategory.Blunt, 16f), 5);
            Assert.Equal(1f, single.HitDamageShare(CeArmorCategory.Blunt, 0f), 5);

            // Ambient heat: Clamp01(1 + max(pen, 0) - rating) evaluated per part.
            Assert.Equal(0.35f, single.HitDamageShare(CeArmorCategory.Heat, 0f, isAmbientDamage: true), 5);
            Assert.Equal(0.55f, single.HitDamageShare(CeArmorCategory.Heat, 0.2f, isAmbientDamage: true), 5);

            // Mixed heat parts: body average is 0.90, so averaging first would yield 0.10,
            // whereas per-part clamping yields 0.5 * 0 + 0.5 * 0.8 = 0.40.
            var mixedHeat = new CeArmorProfile();
            mixedHeat.Add(0.5f, sharp: 0f, blunt: 0f, heat: 1.6f);
            mixedHeat.Add(0.5f, sharp: 0f, blunt: 0f, heat: 0.2f);
            Assert.Equal(0.9f, mixedHeat.Heat, 5);
            Assert.Equal(0.4f, mixedHeat.HitDamageShare(CeArmorCategory.Heat, 0f, isAmbientDamage: true), 5);

            // Category None passes full damage unchanged.
            Assert.Equal(1f, mixedHeat.HitDamageShare(CeArmorCategory.None, 0f));
        }

        [Fact]
        public void MixedHeavyArmorAndUnarmoredPartsRetainNonZeroShareWhenBodyAverageExceedsApPlusTwo()
        {
            // Power vest covering 70% at 20 mm RHA + unarmored limbs covering 30% at 0 mm RHA:
            // body-average sharp is 14 mm RHA (> 6 mm AP + 2.0, where vanilla ArmorDamageFactor = 0),
            // yet 30% of hits land on unarmored parts and deal full damage.
            var armor = new CeArmorProfile();
            armor.Add(0.7f, sharp: 20f, blunt: 40f, heat: 1.0f);
            armor.Add(0.3f, sharp: 0f, blunt: 0f, heat: 0f);

            Assert.True(armor.Sharp > 6f + 2f);
            float share = armor.HitDamageShare(CeArmorCategory.Sharp, 6f);
            Assert.Equal(0.3f, share, 5);
            Assert.True(share > 0f);
        }
    }
}

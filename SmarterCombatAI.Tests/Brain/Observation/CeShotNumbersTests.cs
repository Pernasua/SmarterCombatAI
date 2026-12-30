using System;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class CeShotNumbersTests
    {
        [Fact]
        public void SinePlusNormalCdfIsSymmetricAndContinuousAcrossFastAndQuadratureBranches()
        {
            Assert.Equal(0f, CeShotNumbers.SinePlusNormalCdf(0f, 0f, -0.01f), 6);
            Assert.Equal(1f, CeShotNumbers.SinePlusNormalCdf(0f, 0f, 0f), 6);
            Assert.Equal(0.5f, CeShotNumbers.SinePlusNormalCdf(0f, 1f, 0f), 6);
            Assert.Equal(0.5f, CeShotNumbers.SinePlusNormalCdf(1f, 0f, 0f), 6);

            float amplitude = 1.2f;
            float sigma = 0.1f;
            foreach (float t in new[] { 0.1f, 0.4f, 0.79f, 0.81f, 1.2f, 1.55f })
            {
                float pos = CeShotNumbers.SinePlusNormalCdf(amplitude, sigma, t);
                float neg = CeShotNumbers.SinePlusNormalCdf(amplitude, sigma, -t);
                Assert.Equal(1f, pos + neg, 4);
            }

            // Continuity right across the |t| = a - 4*sigma asymptotic/quadrature boundary (0.80).
            float below = CeShotNumbers.SinePlusNormalCdf(amplitude, sigma, 0.799f);
            float above = CeShotNumbers.SinePlusNormalCdf(amplitude, sigma, 0.801f);
            Assert.InRange(above - below, 0f, 1e-3f);
        }

        [Fact]
        public void BurstHitChanceDecaysMonotonicallyWithDistanceSwayAndCoverUnlikeVanillaPowerFormula()
        {
            // Under CE, ShootingAccuracyPawn spans [0.5, 4.5] (e.g. 2.8 for a skilled shooter).
            // Vanilla's Pow(2.8, distance) grows > 1 and saturates to 1.0 at long range, whereas
            // CE's angular sway/spread/recoil cone decays monotonically with distance.
            const float ceShootingAccuracy = 2.8f;
            var rifle = new CeShotNumbers(sway: 1.15f, spread: 0.07f, recoil: 1.6f, shooting: ceShootingAccuracy, shots: 3);

            float touch = rifle.Accuracy(3f);
            float shortRange = rifle.Accuracy(12f);
            float mediumRange = rifle.Accuracy(25f);
            float longRange = rifle.Accuracy(40f);

            Assert.InRange(touch, 0f, 1f);
            Assert.True(touch > shortRange, $"touch {touch} should exceed short {shortRange}");
            Assert.True(shortRange > mediumRange, $"short {shortRange} should exceed medium {mediumRange}");
            Assert.True(mediumRange > longRange, $"medium {mediumRange} should exceed long {longRange}");
            Assert.True(Math.Pow(ceShootingAccuracy, 25.0) > 1.0);
            Assert.True(mediumRange < 1f);

            // Increasing sway or raising cover height monotonically lowers BurstHitShare.
            CeShotErrors MakeErrors(float swayDeg, float coverHeight, float targetTop = 1f)
            {
                float dist = 20f;
                float scale = dist * ((float)Math.PI / 180f);
                return new CeShotErrors
                {
                    Distance = dist,
                    SwaySide = swayDeg * scale,
                    SwayUp = 0.25f * swayDeg * scale,
                    SigmaSide = 0.08f * scale,
                    SigmaUp = 0.08f * scale,
                    ShootingAccuracy = ceShootingAccuracy,
                    Recoil = 1.6f,
                    Shots = 3,
                    Width = 0.5f,
                    AimHeight = Math.Max(0.65f, (Math.Max(coverHeight, 0f) + targetTop) * 0.5f),
                    Low = coverHeight,
                    Top = targetTop,
                };
            }

            float steady = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 0.4f, coverHeight: 0f));
            float shaky = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 2.2f, coverHeight: 0f));
            Assert.True(steady > shaky);

            float exposed = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 1.1f, coverHeight: 0f));
            float sandbag = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 1.1f, coverHeight: 0.55f));
            float crouchedBehindSandbag = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 1.1f, coverHeight: 0.55f, targetTop: 0.71f));
            float fullWall = CeShotNumbers.BurstHitShare(MakeErrors(swayDeg: 1.1f, coverHeight: 1.2f, targetTop: 1.0f));

            Assert.True(exposed > sandbag);
            Assert.True(sandbag > crouchedBehindSandbag);
            Assert.Equal(0f, fullWall);
        }
    }
}

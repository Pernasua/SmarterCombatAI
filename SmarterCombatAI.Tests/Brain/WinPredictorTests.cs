using System;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class WinPredictorTests
    {
        [Theory]
        [InlineData("schema_v4.json", 296354)]
        [InlineData("schema_v4_power.json", 296738)]
        [InlineData("schema_v4_ce_power.json", 301538)]
        [InlineData("schema_v2.json", 294722)]
        public void UsesTheExportedWorldEncoderAndCalibratedHead(string schemaFile, int parameterCount)
        {
            ObservationSchema schema = TestData.Schema(schemaFile);
            var config = new NetworkConfig(96, 4, 192, 2, 1e-5f);
            var builder = new WeightFileBuilder();
            int count = 0;
            foreach (var tensor in WinPredictor.ExpectedTensors(config, schema))
            {
                int size = 1;
                foreach (int dimension in tensor.Value)
                {
                    size *= dimension;
                }

                var values = new float[size];
                switch (tensor.Key)
                {
                    case "win_pred.world.ctx_ln.b": values[0] = 2f; break;
                    case "win_pred.head.w": values[0] = 0.25f; break;
                    case "win_pred.head.b": values[0] = (float)Math.Log(3) - 0.5f; break;
                }

                builder.Add(tensor.Key, tensor.Value, values);
                count += size;
            }

            var weights = WeightFile.Read(builder.ToArray(), "predictor");
            WinPredictor predictor = WinPredictor.Bind(weights, config, schema);

            Assert.Equal(parameterCount, count);
            Assert.Equal(0.75f, predictor.Estimate(new float[schema.FeatureSize], new byte[schema.TokenMaskSize]), 6);
        }

        [Fact]
        public void SupportsV5GeoBiasWithCompactNetworkAndMatchesZeroInitV5()
        {
            ObservationSchema schema = TestData.Schema("schema_v4_power.json");
            var v5Cfg = new NetworkConfig(96, 4, 192, 2, 1e-5f, archVersion: 2);
            var geoCfg = new NetworkConfig(96, 4, 192, 2, 1e-5f, archVersion: 3);

            var rng = new Random(1337);
            var v5Builder = new WeightFileBuilder();
            var geoBuilder = new WeightFileBuilder();
            int v5Count = 0;
            int geoCount = 0;

            foreach (var tensor in WinPredictor.ExpectedTensors(geoCfg, schema))
            {
                int size = 1;
                foreach (int dim in tensor.Value) size *= dim;
                var values = new float[size];
                bool isGeo = tensor.Key.Contains(".geo1.") || tensor.Key.Contains(".geo2.");
                if (!tensor.Key.Contains(".geo2."))
                {
                    for (int i = 0; i < size; i++) values[i] = (float)(rng.NextDouble() * 0.2 - 0.1);
                }

                geoBuilder.Add(tensor.Key, tensor.Value, values);
                geoCount += size;
                if (!isGeo)
                {
                    v5Builder.Add(tensor.Key, tensor.Value, values);
                    v5Count += size;
                }
            }

            // World geo1 (7->16: 128) + geo2 (16->4: 68) = +196 exact scalars.
            Assert.Equal(v5Count + 196, geoCount);
            Assert.Equal(297126, geoCount);

            var v5Pred = WinPredictor.Bind(WeightFile.Read(v5Builder.ToArray(), "v5"), v5Cfg, schema);
            var geoZeroPred = WinPredictor.Bind(WeightFile.Read(geoBuilder.ToArray(), "v5_geo_zero"), geoCfg, schema);

            var feat = new float[schema.FeatureSize];
            var tmask = new byte[schema.TokenMaskSize];
            for (int i = 0; i < feat.Length; i++) feat[i] = (float)(rng.NextDouble() * 0.4 - 0.2);
            SchemaFamily enemy = schema.Family("enemy");
            SchemaFamily mate = schema.Family("teammate");
            tmask[mate.MaskOffset] = 1;
            tmask[enemy.MaskOffset] = 1;
            tmask[enemy.MaskOffset + 1] = 1;

            // Zero-initialized geo2 must reproduce v5 identically.
            float pV5 = v5Pred.Estimate(feat, tmask);
            float pGeoZero = geoZeroPred.Estimate(feat, tmask);
            Assert.Equal(pV5, pGeoZero, 6);

            // Non-zero geo2 must preserve enemy permutation invariance while shifting prediction when positions move.
            var geoActiveBuilder = new WeightFileBuilder();
            foreach (WeightTensor wt in WeightFile.Read(geoBuilder.ToArray(), "v5_geo_zero").Tensors)
            {
                var copy = (float[])wt.Data.Clone();
                if (wt.Name == "win_pred.world.geo2.w" || wt.Name == "win_pred.world.geo2.b")
                {
                    for (int i = 0; i < copy.Length; i++) copy[i] = (float)(rng.NextDouble() * 0.6 - 0.3);
                }
                geoActiveBuilder.Add(wt.Name, wt.Shape, copy);
            }

            var geoActive = WinPredictor.Bind(WeightFile.Read(geoActiveBuilder.ToArray(), "v5_geo_active"), geoCfg, schema);
            float pBeforeSwap = geoActive.Estimate(feat, tmask);

            var swapped = (float[])feat.Clone();
            int e0 = enemy.RowFeatureOffset(0);
            int e1 = enemy.RowFeatureOffset(1);
            for (int c = 0; c < enemy.Width; c++)
            {
                float tmp = swapped[e0 + c];
                swapped[e0 + c] = swapped[e1 + c];
                swapped[e1 + c] = tmp;
            }

            float pAfterSwap = geoActive.Estimate(swapped, tmask);
            Assert.Equal(pBeforeSwap, pAfterSwap, 5);
            Assert.NotEqual(pV5, pBeforeSwap);
        }
    }
}

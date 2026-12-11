using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain
{
    /// <summary>Estimates the chance that the pawn's side wins from the pawn's observation.</summary>
    public sealed class WinPredictor
    {
        private readonly WorldEncoder encoder;
        private readonly LinearParams head;
        private readonly object sync = new object();

        private WinPredictor(WorldEncoder encoder, LinearParams head)
        {
            this.encoder = encoder;
            this.head = head;
        }

        internal static WinPredictor Bind(WeightFile weights, NetworkConfig config, ObservationSchema schema)
        {
            var spec = new ParameterSpec(config, weights);
            WorldEncoderParameters world = Declare(spec, config, schema, out LinearParams head);
            spec.Finish("win predictor");
            return new WinPredictor(new WorldEncoder(world, config, schema), head);
        }

        internal static IReadOnlyList<KeyValuePair<string, int[]>> ExpectedTensors(NetworkConfig config, ObservationSchema schema)
        {
            var spec = new ParameterSpec(config, null);
            Declare(spec, config, schema, out _);
            return spec.Declared;
        }

        public float Estimate(float[] features, byte[] tokenMask)
        {
            lock (sync)
            {
                encoder.Run(features, tokenMask);
                // The exported head already includes the learned Platt scale and bias.
                float logit = NetworkMath.Dot(encoder.Context, 0, head.Weight, 0, head.In) + head.Bias[0];
                return NetworkMath.Sigmoid(logit);
            }
        }

        private static WorldEncoderParameters Declare(ParameterSpec spec, NetworkConfig config, ObservationSchema schema,
            out LinearParams head)
        {
            WorldEncoderParameters world = WorldEncoderParameters.Declare(spec, config, schema, "win_pred.world");
            head = spec.Linear("win_pred.head", config.DModel, 1);
            return world;
        }
    }
}

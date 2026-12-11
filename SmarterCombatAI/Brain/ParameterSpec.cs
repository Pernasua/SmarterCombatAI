using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain
{
    internal sealed class ParameterSpec
    {
        private const int ListedProblems = 8;

        private readonly NetworkConfig config;
        private readonly WeightFile weights;
        private readonly HashSet<string> declaredNames = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> missing = new List<string>();
        private readonly List<string> wrongShape = new List<string>();

        /// <param name="weights">The file to bind, or null to only list the tensors.</param>
        public ParameterSpec(NetworkConfig config, WeightFile weights)
        {
            this.config = config;
            this.weights = weights;
        }

        public List<KeyValuePair<string, int[]>> Declared { get; } = new List<KeyValuePair<string, int[]>>();

        public long ParameterCount { get; private set; }

        public LinearParams Linear(string prefix, int inDim, int outDim)
        {
            float[] weight = Tensor(prefix + ".w", outDim, inDim);
            float[] bias = Tensor(prefix + ".b", outDim);
            return new LinearParams(weight, bias, inDim, outDim);
        }

        public LayerNormParams Norm(string prefix)
        {
            return new LayerNormParams(Tensor(prefix + ".w", config.DModel), Tensor(prefix + ".b", config.DModel));
        }

        public TokenEncoderParams Encoder(string prefix, int inDim, bool typeEmbedding)
        {
            int d = config.DModel;
            LinearParams fc1 = Linear(prefix + ".fc1", inDim, d);
            LayerNormParams ln1 = Norm(prefix + ".ln1");
            LinearParams fc2 = Linear(prefix + ".fc2", d, d);
            float[] type = typeEmbedding ? Tensor(prefix + ".type_emb", 1, 1, d) : null;
            return new TokenEncoderParams(fc1, ln1, fc2, type);
        }

        public float[] Embedding(string name)
        {
            return Tensor(name, 1, 1, config.DModel);
        }

        public SelfAttentionParams Self(string prefix)
        {
            int d = config.DModel;
            return new SelfAttentionParams(
                Norm(prefix + ".ln1"),
                Linear(prefix + ".qkv", d, 3 * d),
                Linear(prefix + ".out", d, d),
                Norm(prefix + ".ln2"),
                Linear(prefix + ".ffn1", d, config.FfnDim),
                Linear(prefix + ".ffn2", config.FfnDim, d));
        }

        public CrossAttentionParams Cross(string prefix)
        {
            int d = config.DModel;
            return new CrossAttentionParams(
                Norm(prefix + ".ln_q"),
                Norm(prefix + ".ln_kv"),
                Linear(prefix + ".q", d, d),
                Linear(prefix + ".kv", d, 2 * d),
                Linear(prefix + ".out", d, d),
                Norm(prefix + ".ln_ffn"),
                Linear(prefix + ".ffn1", d, config.FfnDim),
                Linear(prefix + ".ffn2", config.FfnDim, d));
        }

        /// <summary>Throws one error listing every missing, extra and misshapen tensor.</summary>
        public void Finish(string network = "actor")
        {
            var extra = new List<string>();
            foreach (WeightTensor tensor in weights.Tensors)
            {
                if (!declaredNames.Contains(tensor.Name))
                {
                    extra.Add(tensor.Name + " " + tensor.ShapeText);
                }
            }

            var parts = new List<string>();
            if (missing.Count > 0)
            {
                parts.Add(missing.Count + " missing (" + List(missing) + ")");
            }

            if (extra.Count > 0)
            {
                parts.Add(extra.Count + " extra (" + List(extra) + ")");
            }

            if (wrongShape.Count > 0)
            {
                parts.Add(wrongShape.Count + " with the wrong shape (" + List(wrongShape) + ")");
            }

            if (parts.Count > 0)
            {
                throw new ModelFormatException(weights.File, "the tensors do not match the " + network + " network: "
                    + string.Join("; ", parts.ToArray()));
            }
        }

        private float[] Tensor(string name, params int[] shape)
        {
            Declared.Add(new KeyValuePair<string, int[]>(name, shape));
            declaredNames.Add(name);
            long size = 1;
            foreach (int dim in shape)
            {
                size *= dim;
            }

            ParameterCount += size;
            if (weights == null)
            {
                return null;
            }

            if (!weights.TryGet(name, out WeightTensor tensor))
            {
                missing.Add(name + " " + WeightTensor.FormatShape(shape));
                return null;
            }

            if (!SameShape(tensor.Shape, shape))
            {
                wrongShape.Add(name + " is " + tensor.ShapeText + ", the network needs " + WeightTensor.FormatShape(shape));
                return null;
            }

            return tensor.Data;
        }

        private static bool SameShape(int[] a, int[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static string List(List<string> items)
        {
            if (items.Count <= ListedProblems)
            {
                return string.Join(", ", items.ToArray());
            }

            return string.Join(", ", items.GetRange(0, ListedProblems).ToArray()) + " and " + (items.Count - ListedProblems) + " more";
        }
    }
}

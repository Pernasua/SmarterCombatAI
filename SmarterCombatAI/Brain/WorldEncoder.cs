using System;

namespace SmarterCombatAI.Brain
{
    /// <summary>Builds contextualized world tokens and the pooled context using reusable scratch buffers.</summary>
    internal sealed class WorldEncoder
    {
        public const int VerbToken = 1;

        // Verified v1-prefix feature offsets shared across all RimWorld schemas (RimWorldActor).
        public const int SelfStanceWarmupCol = 11;
        public const int SelfIntentMoveCol = 33;
        public const int SelfIntentAttackCol = 34;
        public const int SelfIntentHasTargetCol = 35;
        public const int SelfIntentDxCol = 36;
        public const int SelfIntentDzCol = 37;
        public const float IntentPosTolerance = 0.004f;

        private readonly WorldEncoderParameters p;
        private readonly bool isV5;
        private readonly bool hasGeoBias;
        private readonly int d;
        private readonly int heads;
        private readonly int headDim;
        private readonly int ffn;
        private readonly float eps;
        private readonly float attentionScale;
        private readonly int worldTokens;
        private readonly FamilyRows[] worldFamilies;
        private readonly SchemaFamily self;
        private readonly SchemaFamily context;
        private readonly SchemaFamily enemy;
        private readonly SchemaFamily structure;
        private readonly float[] world;
        private readonly bool[] worldValid;
        private readonly float[] norm;
        private readonly float[] qkv;
        private readonly float[] attention;
        private readonly float[] scores;
        private readonly float[] query;
        private readonly float[] row;
        private readonly float[] hidden;
        private readonly float[] wide;
        private readonly float[] keyValue;
        private readonly float[] context2;
        private readonly float[] hContext;
        private readonly float[] tokenPosX;
        private readonly float[] tokenPosZ;
        private readonly bool[] tokenHasPos;
        private readonly bool[] tokenIsAlly;
        private readonly bool[] tokenIsEnemy;
        private readonly bool[] tokenIsEnv;
        private readonly float[] worldGeoBias;
        private readonly float[] geoIn;
        private readonly float[] geoHidden;
        private readonly float[] geoOut;

        public WorldEncoder(WorldEncoderParameters parameters, NetworkConfig config, ObservationSchema schema, int crossAttentionRows = 0)
        {
            p = parameters;
            isV5 = config.IsV5;
            hasGeoBias = config.HasGeoBias;
            d = config.DModel;
            heads = config.Heads;
            headDim = config.HeadDim;
            ffn = config.FfnDim;
            eps = config.LayerNormEps;
            attentionScale = 1f / (float)Math.Sqrt(headDim);

            self = schema.Family("self");
            context = schema.Family("context");
            SchemaFamily verb = schema.Family("verb");
            SchemaFamily mate = schema.Family("teammate");
            enemy = schema.Family("enemy");
            structure = schema.Family("structure");
            SchemaFamily cell = schema.Family("cell_target");
            SchemaFamily hazard = schema.Family("hazard");
            SchemaFamily ability = schema.Family("ability");
            TeammateToken = VerbToken + verb.Rows;
            EnemyToken = TeammateToken + mate.Rows;
            StructureToken = EnemyToken + enemy.Rows;
            int cellToken = StructureToken + structure.Rows;
            int hazardToken = cellToken + cell.Rows;
            AbilityToken = hazardToken + hazard.Rows;
            worldTokens = AbilityToken + ability.Rows;
            worldFamilies = new[]
            {
                new FamilyRows(verb, p.EncVerb, VerbToken),
                new FamilyRows(mate, p.EncTeammate, TeammateToken),
                new FamilyRows(enemy, p.EncEnemy, EnemyToken),
                new FamilyRows(structure, p.EncStructure, StructureToken),
                new FamilyRows(cell, p.EncCellTarget, cellToken),
                new FamilyRows(hazard, p.EncHazard, hazardToken),
                new FamilyRows(ability, p.EncAbility, AbilityToken),
            };

            int maxTokens = Math.Max(worldTokens, crossAttentionRows);
            world = new float[worldTokens * d];
            worldValid = new bool[worldTokens];
            norm = new float[maxTokens * d];
            qkv = new float[maxTokens * 3 * d];
            attention = new float[maxTokens * d];
            scores = new float[maxTokens];
            query = new float[crossAttentionRows * d];
            row = new float[d];
            hidden = new float[Math.Max(ffn, d)];
            wide = new float[d];
            keyValue = crossAttentionRows == 0 ? Array.Empty<float>() : new float[worldTokens * 2 * d];
            context2 = new float[2 * d];
            hContext = new float[d];
            if (hasGeoBias)
            {
                tokenPosX = new float[worldTokens];
                tokenPosZ = new float[worldTokens];
                tokenHasPos = new bool[worldTokens];
                tokenIsAlly = new bool[worldTokens];
                tokenIsEnemy = new bool[worldTokens];
                tokenIsEnv = new bool[worldTokens];
                worldGeoBias = new float[heads * worldTokens * worldTokens];
                geoIn = new float[7];
                geoHidden = new float[16];
                geoOut = new float[heads];

                // Static per-slot spatial/allegiance flags matching mlx-rl WorldEncoderSpec::forward.
                tokenHasPos[0] = true;
                tokenIsAlly[0] = true;
                for (int i = TeammateToken; i < EnemyToken; i++)
                {
                    tokenHasPos[i] = true;
                    tokenIsAlly[i] = true;
                }

                for (int i = EnemyToken; i < StructureToken; i++)
                {
                    tokenHasPos[i] = true;
                    tokenIsEnemy[i] = true;
                }

                for (int i = StructureToken; i < AbilityToken; i++)
                {
                    tokenHasPos[i] = true;
                    tokenIsEnv[i] = true;
                }
            }
        }

        public int TeammateToken { get; }
        public int EnemyToken { get; }
        public int StructureToken { get; }
        public int AbilityToken { get; }
        public float[] Tokens => world;
        public float[] Context => hContext;

        public void Run(float[] features, byte[] tokenMask)
        {
            // Stage 1: the world tokens. Self and context are encoded apart and summed into token 0.
            Array.Clear(world, 0, world.Length);
            Array.Clear(worldValid, 0, worldValid.Length);
            Encode(features, self.FeatureOffset, p.EncSelf, world, 0);
            Encode(features, context.FeatureOffset, p.EncContext, row, 0);
            for (int c = 0; c < d; c++)
            {
                world[c] += row[c];
            }

            worldValid[0] = true;
            foreach (FamilyRows family in worldFamilies)
            {
                for (int r = 0; r < family.Family.Rows; r++)
                {
                    if (tokenMask[family.Family.MaskOffset + r] == 0)
                    {
                        continue;
                    }

                    int token = family.FirstToken + r;
                    worldValid[token] = true;
                    Encode(features, family.Family.RowFeatureOffset(r), family.Encoder, world, token * d);
                }
            }

            if (isV5)
            {
                int selfBase = self.FeatureOffset;
                bool intentAttack = features[selfBase + SelfIntentAttackCol] > 0.5f
                    && features[selfBase + SelfIntentHasTargetCol] > 0.5f;
                if (intentAttack)
                {
                    bool selfWarmup = features[selfBase + SelfStanceWarmupCol] > 0.5f;
                    float intentDx = features[selfBase + SelfIntentDxCol];
                    float intentDz = features[selfBase + SelfIntentDzCol];
                    AddIntentTargetEmbeddings(features, tokenMask, enemy, EnemyToken, intentDx, intentDz, selfWarmup);
                    AddIntentTargetEmbeddings(features, tokenMask, structure, StructureToken, intentDx, intentDz, selfWarmup);
                }
            }

            if (hasGeoBias)
            {
                ComputeWorldGeoBias(features);
            }

            // Stage 2: Pre-LN self-attention over the world tokens.
            for (int i = 0; i < p.WorldBlocks.Length; i++)
            {
                SelfAttention(p.WorldBlocks[i], world, worldValid, worldTokens, hasGeoBias ? worldGeoBias : null);
            }

            // Pooling: token 0 and the masked attention pool, projected into the context vector.
            Array.Copy(world, 0, context2, 0, d);
            MaskedPool(p.PoolScore, world, worldValid, worldTokens, context2, d);

            NetworkMath.Linear(context2, 0, 0, p.ContextProj, row, 0, 0, 1);
            NetworkMath.SiluInPlace(row, 0, d);
            NetworkMath.LayerNorm(row, 0, p.ContextNorm, eps, hContext, 0, d);
        }

        private void AddIntentTargetEmbeddings(float[] features, byte[] tokenMask, SchemaFamily family, int firstToken,
            float intentDx, float intentDz, bool selfWarmup)
        {
            float[] targetEmb = p.CurrentTargetEmbedding;
            float[] warmupEmb = p.CurrentTargetWarmupEmbedding;
            for (int r = 0; r < family.Rows; r++)
            {
                if (tokenMask[family.MaskOffset + r] == 0)
                {
                    continue;
                }

                int rowOffset = family.RowFeatureOffset(r);
                if (Math.Abs(features[rowOffset] - intentDx) < IntentPosTolerance
                    && Math.Abs(features[rowOffset + 1] - intentDz) < IntentPosTolerance)
                {
                    int tokenOffset = (firstToken + r) * d;
                    for (int c = 0; c < d; c++)
                    {
                        world[tokenOffset + c] += targetEmb[c];
                    }

                    if (selfWarmup)
                    {
                        for (int c = 0; c < d; c++)
                        {
                            world[tokenOffset + c] += warmupEmb[c];
                        }
                    }
                }
            }
        }

        /// <summary>MaskedAttentionPoolSpec::forward: outputs zero when no row is valid.</summary>
        public void MaskedPool(LinearParams poolScore, float[] rows, bool[] rowValid, int rowCount, float[] dest, int destOffset)
        {
            Array.Clear(dest, destOffset, d);
            bool anyValid = false;
            float bias = poolScore.Bias[0];
            for (int j = 0; j < rowCount; j++)
            {
                if (rowValid[j])
                {
                    anyValid = true;
                    scores[j] = NetworkMath.Dot(rows, j * d, poolScore.Weight, 0, d) + bias;
                }
                else
                {
                    scores[j] = NetworkMath.MaskedLogit;
                }
            }

            if (!anyValid)
            {
                return;
            }

            NetworkMath.Softmax(scores, 0, rowCount, rowValid);
            for (int j = 0; j < rowCount; j++)
            {
                if (!rowValid[j])
                {
                    continue;
                }

                float weight = scores[j];
                int at = j * d;
                for (int c = 0; c < d; c++)
                {
                    dest[destOffset + c] += rows[at + c] * weight;
                }
            }
        }

        // TokenEncoderSpec::forward: Linear, LayerNorm, SiLU, Linear, plus the type embedding.
        public void Encode(float[] input, int offset, TokenEncoderParams encoder, float[] dest, int destOffset)
        {
            NetworkMath.Linear(input, offset, 0, encoder.Fc1, hidden, 0, 0, 1);
            NetworkMath.LayerNorm(hidden, 0, encoder.Ln1, eps, wide, 0, d);
            NetworkMath.SiluInPlace(wide, 0, d);
            NetworkMath.Linear(wide, 0, 0, encoder.Fc2, dest, destOffset, 0, 1);
            float[] type = encoder.TypeEmbedding;
            if (type != null)
            {
                for (int c = 0; c < d; c++)
                {
                    dest[destOffset + c] += type[c];
                }
            }
        }

        private void ComputeWorldGeoBias(float[] features)
        {
            Array.Clear(tokenPosX, 0, worldTokens);
            Array.Clear(tokenPosZ, 0, worldTokens);
            // Token 0 (self) sits at (0, 0); read (dx, dz) from cols 0..1 of each valid spatial family.
            foreach (FamilyRows family in worldFamilies)
            {
                if (family.FirstToken < TeammateToken || family.FirstToken >= AbilityToken)
                {
                    continue;
                }

                for (int r = 0; r < family.Family.Rows; r++)
                {
                    int token = family.FirstToken + r;
                    if (!worldValid[token])
                    {
                        continue;
                    }

                    int rowOffset = family.Family.RowFeatureOffset(r);
                    tokenPosX[token] = features[rowOffset];
                    tokenPosZ[token] = features[rowOffset + 1];
                }
            }

            Array.Clear(worldGeoBias, 0, worldGeoBias.Length);
            int headStride = worldTokens * worldTokens;
            for (int i = 0; i < worldTokens; i++)
            {
                if (!worldValid[i] || !tokenHasPos[i])
                {
                    continue;
                }

                float xi = tokenPosX[i];
                float zi = tokenPosZ[i];
                bool ai = tokenIsAlly[i];
                bool ei = tokenIsEnemy[i];
                bool vi = tokenIsEnv[i];
                int rowBase = i * worldTokens;
                for (int j = 0; j < worldTokens; j++)
                {
                    if (!worldValid[j] || !tokenHasPos[j])
                    {
                        continue;
                    }

                    float dx = xi - tokenPosX[j];
                    float dz = zi - tokenPosZ[j];
                    float dist = (float)Math.Sqrt(dx * dx + dz * dz + 1e-4f);
                    geoIn[0] = dx;
                    geoIn[1] = dz;
                    geoIn[2] = dist;
                    geoIn[3] = NetworkMath.Exp(-8.0f * dist);
                    geoIn[4] = (ai && tokenIsAlly[j]) || (ei && tokenIsEnemy[j]) ? 1f : 0f;
                    geoIn[5] = (ai && tokenIsEnemy[j]) || (ei && tokenIsAlly[j]) ? 1f : 0f;
                    geoIn[6] = (vi || tokenIsEnv[j]) ? 1f : 0f;

                    NetworkMath.Linear(geoIn, 0, 0, p.Geo1, geoHidden, 0, 0, 1);
                    NetworkMath.SiluInPlace(geoHidden, 0, 16);
                    NetworkMath.Linear(geoHidden, 0, 0, p.Geo2, geoOut, 0, 0, 1);
                    for (int h = 0; h < heads; h++)
                    {
                        worldGeoBias[h * headStride + rowBase + j] = geoOut[h];
                    }
                }
            }
        }

        // SelfAttentionBlockSpec::forward on the present tokens: LN, QKV, SDPA (MLX's CPU fallback:
        // q times the scale, q k^T, masked scores at -FLT_MAX, precise softmax, times v), the output
        // projection's residual, then LN, the SiLU feed-forward and its residual.
        public void SelfAttention(SelfAttentionParams block, float[] rows, bool[] rowValid, int rowCount,
            float[] attnBias = null)
        {
            int stride = 3 * d;
            for (int n = 0; n < rowCount; n++)
            {
                if (rowValid[n])
                {
                    NetworkMath.LayerNorm(rows, n * d, block.Ln1, eps, norm, n * d, d);
                    NetworkMath.Linear(norm, n * d, 0, block.Qkv, qkv, n * stride, 0, 1);
                }
            }

            for (int n = 0; n < rowCount; n++)
            {
                if (rowValid[n])
                {
                    Attend(qkv, n * stride, qkv, stride, d, 2 * d, rowValid, rowCount, attention, n * d, attnBias, n);
                }
            }

            for (int n = 0; n < rowCount; n++)
            {
                if (rowValid[n])
                {
                    Residual(rows, n * d, attention, n * d, block.OutProj, block.Ln2, block.Ffn1, block.Ffn2);
                }
            }
        }

        // CrossAttentionBlockSpec::forward: the queries' rows attend to the present world tokens.
        public void CrossAttention(CrossAttentionParams block, float[] rows, bool[] rowValid, int rowCount)
        {
            int stride = 2 * d;
            for (int j = 0; j < worldTokens; j++)
            {
                if (worldValid[j])
                {
                    NetworkMath.LayerNorm(world, j * d, block.LnKv, eps, norm, j * d, d);
                    NetworkMath.Linear(norm, j * d, 0, block.Kv, keyValue, j * stride, 0, 1);
                }
            }

            for (int r = 0; r < rowCount; r++)
            {
                if (rowValid[r])
                {
                    NetworkMath.LayerNorm(rows, r * d, block.LnQ, eps, row, 0, d);
                    NetworkMath.Linear(row, 0, 0, block.Q, query, r * d, 0, 1);
                    Attend(query, r * d, keyValue, stride, 0, d, worldValid, worldTokens, attention, r * d);
                }
            }

            for (int r = 0; r < rowCount; r++)
            {
                if (rowValid[r])
                {
                    Residual(rows, r * d, attention, r * d, block.OutProj, block.LnFfn, block.Ffn1, block.Ffn2);
                }
            }
        }

        // One query row against every valid key/value token, each head apart: keys at keyStride * j + keyOffset,
        // values at keyStride * j + valueOffset.
        private void Attend(float[] q, int qOffset, float[] kv, int keyStride, int keyOffset, int valueOffset,
            bool[] kvValid, int kvTokens, float[] dest, int destOffset, float[] attnBias = null, int queryRow = 0)
        {
            int headStride = attnBias != null ? kvTokens * kvTokens : 0;
            for (int h = 0; h < heads; h++)
            {
                int headOffset = h * headDim;
                int biasOffset = attnBias != null ? h * headStride + queryRow * kvTokens : 0;
                NetworkMath.AttendHead(q, qOffset + headOffset, attentionScale, kv, keyStride, keyOffset + headOffset,
                    valueOffset + headOffset, kvValid, kvTokens, headDim, row, scores, dest, destOffset + headOffset,
                    attnBias, biasOffset);
            }
        }

        // y = x + out(attention); x = y + ffn2(silu(ffn1(ln(y)))).
        private void Residual(float[] x, int xOffset, float[] attended, int attendedOffset, LinearParams outProj,
            LayerNormParams ln, LinearParams ffn1, LinearParams ffn2)
        {
            NetworkMath.Linear(attended, attendedOffset, 0, outProj, row, 0, 0, 1);
            for (int c = 0; c < d; c++)
            {
                x[xOffset + c] += row[c];
            }

            NetworkMath.LayerNorm(x, xOffset, ln, eps, row, 0, d);
            NetworkMath.Linear(row, 0, 0, ffn1, hidden, 0, 0, 1);
            NetworkMath.SiluInPlace(hidden, 0, ffn);
            NetworkMath.Linear(hidden, 0, 0, ffn2, row, 0, 0, 1);
            for (int c = 0; c < d; c++)
            {
                x[xOffset + c] += row[c];
            }
        }

        private struct FamilyRows
        {
            public FamilyRows(SchemaFamily family, TokenEncoderParams encoder, int firstToken)
            {
                Family = family;
                Encoder = encoder;
                FirstToken = firstToken;
            }

            public SchemaFamily Family { get; }

            public TokenEncoderParams Encoder { get; }

            public int FirstToken { get; }
        }
    }
}

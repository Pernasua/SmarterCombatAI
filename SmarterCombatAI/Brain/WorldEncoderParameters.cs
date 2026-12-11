using System.Globalization;

namespace SmarterCombatAI.Brain
{
    /// <summary>The world-token encoder shared by the actor and the independent win predictor.</summary>
    internal sealed class WorldEncoderParameters
    {
        public TokenEncoderParams EncSelf { get; private set; }

        public TokenEncoderParams EncContext { get; private set; }

        public TokenEncoderParams EncVerb { get; private set; }

        public TokenEncoderParams EncTeammate { get; private set; }

        public TokenEncoderParams EncEnemy { get; private set; }

        public TokenEncoderParams EncStructure { get; private set; }

        public TokenEncoderParams EncCellTarget { get; private set; }

        public TokenEncoderParams EncHazard { get; private set; }

        /// <summary>The ability rows' encoder; null for a schema without Use ability.</summary>
        public TokenEncoderParams EncAbility { get; private set; }

        /// <summary>V5 intent-target match embeddings added to matching enemy/structure tokens; null for v4.</summary>
        public float[] CurrentTargetEmbedding { get; private set; }

        public float[] CurrentTargetWarmupEmbedding { get; private set; }

        /// <summary>V5_geo (arch_version &gt;= 3) 2D pairwise geometric attention bias MLP (7 -&gt; 16 -&gt; Heads); null for v4/v5.</summary>
        public LinearParams Geo1 { get; private set; }

        public LinearParams Geo2 { get; private set; }

        public SelfAttentionParams[] WorldBlocks { get; private set; }

        public LinearParams PoolScore { get; private set; }

        public LinearParams ContextProj { get; private set; }

        public LayerNormParams ContextNorm { get; private set; }

        public static WorldEncoderParameters Declare(ParameterSpec spec, NetworkConfig config,
            ObservationSchema schema, string prefix)
        {
            int d = config.DModel;
            var p = new WorldEncoderParameters();
            p.EncSelf = spec.Encoder(prefix + ".enc_self", schema.Family("self").Width, true);
            p.EncContext = spec.Encoder(prefix + ".enc_ctx", schema.Family("context").Width, false);
            p.EncVerb = spec.Encoder(prefix + ".enc_verb", schema.Family("verb").Width, true);
            p.EncTeammate = spec.Encoder(prefix + ".enc_mate", schema.Family("teammate").Width, true);
            p.EncEnemy = spec.Encoder(prefix + ".enc_enemy", schema.Family("enemy").Width, true);
            p.EncStructure = spec.Encoder(prefix + ".enc_struct", schema.Family("structure").Width, true);
            p.EncCellTarget = spec.Encoder(prefix + ".enc_cell", schema.Family("cell_target").Width, true);
            p.EncHazard = spec.Encoder(prefix + ".enc_hazard", schema.Family("hazard").Width, true);
            if (schema.Actions.HasAbilities)
            {
                p.EncAbility = spec.Encoder(prefix + ".enc_ability", schema.Family("ability").Width, true);
            }

            if (config.IsV5)
            {
                p.CurrentTargetEmbedding = spec.Embedding(prefix + ".cur_target_emb");
                p.CurrentTargetWarmupEmbedding = spec.Embedding(prefix + ".cur_target_warmup_emb");
            }

            if (config.HasGeoBias)
            {
                p.Geo1 = spec.Linear(prefix + ".geo1", 7, 16);
                p.Geo2 = spec.Linear(prefix + ".geo2", 16, config.Heads);
            }

            var blocks = new SelfAttentionParams[config.WorldLayers];
            for (int i = 0; i < config.WorldLayers; i++)
            {
                string layer = prefix + ".world_blk" + i.ToString(CultureInfo.InvariantCulture);
                blocks[i] = spec.Self(layer);
            }

            p.WorldBlocks = blocks;
            p.PoolScore = spec.Linear(prefix + ".pool.score", d, 1);
            p.ContextProj = spec.Linear(prefix + ".ctx_proj", 2 * d, d);
            p.ContextNorm = spec.Norm(prefix + ".ctx_ln");

            return p;
        }
    }
}

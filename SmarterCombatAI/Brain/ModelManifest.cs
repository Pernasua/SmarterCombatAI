using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SmarterCombatAI.Brain
{
    /// <summary>A file of the model folder as model.json lists it.</summary>
    public sealed class ModelFileEntry
    {
        internal ModelFileEntry(string file, long bytes, string sha256)
        {
            File = file;
            Bytes = bytes;
            Sha256 = sha256;
        }

        /// <summary>The file's name inside the model folder.</summary>
        public string File { get; }

        public long Bytes { get; }

        /// <summary>Lower-case hex SHA-256 of the file's bytes.</summary>
        public string Sha256 { get; }
    }

    /// <summary>The observation schema a model trained on, as model.json names it.</summary>
    public sealed class SchemaIdentity
    {
        internal SchemaIdentity(string name, string format, int version, int featureSize, int tokenMaskSize, int actionMaskSize)
        {
            Name = name;
            Format = format;
            Version = version;
            FeatureSize = featureSize;
            TokenMaskSize = tokenMaskSize;
            ActionMaskSize = actionMaskSize;
        }

        /// <summary>The simulator's short name: v2, v3_ce, v4 or v4_ce.</summary>
        public string Name { get; }

        public string Format { get; }

        public int Version { get; }

        public int FeatureSize { get; }

        public int TokenMaskSize { get; }

        public int ActionMaskSize { get; }
    }

    /// <summary>Where a packaged actor came from (informational).</summary>
    public sealed class ModelSource
    {
        internal ModelSource(string host, string run, string stage, int update, string path)
        {
            Host = host;
            Run = run;
            Stage = stage;
            Update = update;
            Path = path;
        }

        public string Host { get; }

        public string Run { get; }

        public string Stage { get; }

        /// <summary>The PPO update the checkpoint was saved at.</summary>
        public int Update { get; }

        public string Path { get; }
    }

    /// <summary>
    /// model.json, format <c>sca-model-folder-1</c>: the network config the tensors cannot tell, the
    /// schema the actor trained on, the folder's files with their sizes and checksums, and the run they
    /// came from. <c>ruleset</c> says which game the model plays: <c>vanilla</c> or <c>combat_extended</c>.
    /// Members this reader does not name are informational.
    /// </summary>
    public sealed class ModelManifest
    {
        public const string FormatName = "sca-model-folder-1";

        private JsonValue winPredictor;

        private ModelManifest() { }

        public string Name { get; private set; }

        public NetworkConfig Network { get; private set; }

        /// <summary>The scalar count model.json records for the actor's tensors.</summary>
        public long ParameterCount { get; private set; }

        public ModelFileEntry Weights { get; private set; }

        public ModelFileEntry SchemaFile { get; private set; }

        public SchemaIdentity Schema { get; private set; }

        /// <summary>The game the model plays: its <c>ruleset</c> label, or its schema's ruleset when it has no label.</summary>
        public ModelRuleset Ruleset { get; private set; }

        public ModelSource Source { get; private set; }

        internal Version ReleaseVersion { get; private set; }

        internal DateTimeOffset PackagedAt { get; private set; }

        internal ModelFileEntry ReadWinPredictor()
        {
            return winPredictor == null ? null : ReadWeights(winPredictor);
        }

        /// <summary>The predictor can use a smaller network than its paired actor.</summary>
        internal NetworkConfig ReadWinPredictorNetwork()
        {
            if (winPredictor == null)
                return null;

            JsonValue network = winPredictor.OptionalMember("network");
            return network == null ? Network : ParseNetwork(network);
        }

        public static ModelManifest ReadFile(string path)
        {
            string text;
            try
            {
                text = System.IO.File.ReadAllText(path, new UTF8Encoding(false, true));
            }
            catch (FileNotFoundException e)
            {
                throw new ModelFormatException(path, "no model.json: not a model folder", e);
            }
            catch (DirectoryNotFoundException e)
            {
                throw new ModelFormatException(path, "no such model folder", e);
            }
            catch (IOException e)
            {
                throw new ModelFormatException(path, "cannot read model.json: " + e.Message, e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new ModelFormatException(path, "cannot read model.json: " + e.Message, e);
            }
            catch (DecoderFallbackException e)
            {
                throw new ModelFormatException(path, "model.json is not UTF-8: " + e.Message, e);
            }

            return Parse(text, path);
        }

        public static ModelManifest Parse(string json, string file)
        {
            JsonValue root = JsonValue.Parse(json, file);
            JsonValue format = root.Member("format");
            if (format.AsString() != FormatName)
            {
                throw format.Error("expected " + FormatName + ", found " + format.AsString());
            }

            var manifest = new ModelManifest { Name = root.Member("name").AsString() };

            JsonValue network = root.Member("network");
            manifest.Network = ParseNetwork(network);

            manifest.ParameterCount = network.Member("parameters").AsLong();

            manifest.Weights = ReadWeights(root.Member("weights"));
            manifest.winPredictor = root.OptionalMember("win_predictor");

            JsonValue schema = root.Member("schema");
            manifest.SchemaFile = ReadEntry(schema);
            manifest.Schema = new SchemaIdentity(schema.Member("name").AsString(), schema.Member("format").AsString(),
                schema.Member("version").AsInt(), schema.Member("feature_size").AsInt(),
                schema.Member("token_mask_size").AsInt(), schema.Member("action_mask_size").AsInt());
            manifest.Ruleset = ReadRuleset(root.OptionalMember("ruleset"), schema.Member("name"));

            JsonValue source = root.Member("source");
            manifest.Source = new ModelSource(source.Member("host").AsString(), source.Member("run").AsString(),
                source.Member("stage").AsString(), source.Member("update").AsInt(), source.Member("path").AsString());
            // Release numbers live in run names such as v4-grandmaster, v6.0-vanilla-gear and v6.12_dlc.
            // Schema and network versions can stay unchanged across releases.
            manifest.ReleaseVersion = ParseReleaseVersion(manifest.Source.Run);

            JsonValue packaged = root.OptionalMember("packaged");
            JsonValue date = packaged?.Kind == JsonValueKind.Object ? packaged.OptionalMember("date") : null;
            if (date?.Kind == JsonValueKind.String && DateTimeOffset.TryParse(date.AsString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out DateTimeOffset timestamp))
                manifest.PackagedAt = timestamp;
            return manifest;
        }

        public static Version ParseReleaseVersion(string run)
        {
            if (string.IsNullOrEmpty(run) || (run[0] != 'v' && run[0] != 'V'))
            {
                return null;
            }

            int end = 1;
            while (end < run.Length && ((run[end] >= '0' && run[end] <= '9') || run[end] == '.'))
            {
                end++;
            }

            if (end <= 1)
            {
                return null;
            }

            string number = run.Substring(1, end - 1);
            return Version.TryParse(number.Contains('.') ? number : number + ".0", out Version version)
                ? version
                : null;
        }

        private static NetworkConfig ParseNetwork(JsonValue network)
        {
            try
            {
                JsonValue archValue = network.OptionalMember("arch_version");
                int archVersion = archValue == null ? 1 : archValue.AsInt();
                return new NetworkConfig(network.Member("d_model").AsInt(), network.Member("n_heads").AsInt(),
                    network.Member("ffn_dim").AsInt(), network.Member("n_world_layers").AsInt(),
                    network.Member("layer_norm_eps").AsFloat(), archVersion);
            }
            catch (ArgumentException e)
            {
                throw network.Error(e.Message);
            }
        }

        /// <summary>
        /// The label decides. A schema this mod knows must agree with it, and stands in for it in a
        /// package written before the label existed; an unknown schema has to carry the label.
        /// </summary>
        private static ModelRuleset ReadRuleset(JsonValue label, JsonValue schemaName)
        {
            string schema = schemaName.AsString();
            ModelRuleset? known = ModelRulesets.OfSchema(schema);
            if (label == null)
            {
                if (known == null)
                {
                    throw schemaName.Error("this mod does not know the schema " + schema + ", so model.json must say which game the model plays: add \"ruleset\": \""
                        + ModelRulesets.VanillaLabel + "\" or \"ruleset\": \"" + ModelRulesets.CombatExtendedLabel + "\"");
                }

                return known.Value;
            }

            if (!ModelRulesets.TryParse(label.AsString(), out ModelRuleset ruleset))
            {
                throw label.Error("expected " + ModelRulesets.VanillaLabel + " or " + ModelRulesets.CombatExtendedLabel
                    + ", found " + label.AsString());
            }

            if (known != null && known.Value != ruleset)
            {
                throw label.Error("the label says " + label.AsString() + " but " + schema + " is a "
                    + ModelRulesets.Label(known.Value) + " schema");
            }

            return ruleset;
        }

        private static ModelFileEntry ReadWeights(JsonValue weights)
        {
            JsonValue format = weights.Member("format");
            if (format.AsString() != WeightFile.Magic)
            {
                throw format.Error("expected " + WeightFile.Magic);
            }

            return ReadEntry(weights);
        }

        private static ModelFileEntry ReadEntry(JsonValue entry)
        {
            JsonValue fileValue = entry.Member("file");
            string file = fileValue.AsString();
            if (file is "" or "." or ".." || file.AsSpan().IndexOfAny('/', '\\', ':') >= 0)
            {
                throw fileValue.Error("\"" + file + "\" is not a file name inside the model folder");
            }

            long bytes = entry.Member("bytes").AsLong();
            if (bytes < 0)
            {
                throw entry.Member("bytes").Error("negative size");
            }

            JsonValue shaValue = entry.Member("sha256");
            string sha = shaValue.AsString();
            if (sha.Length != 64 || !IsLowerHex(sha))
            {
                throw shaValue.Error("expected 64 lower-case hex digits");
            }

            return new ModelFileEntry(file, bytes, sha);
        }

        private static bool IsLowerHex(string text)
        {
            foreach (char c in text)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

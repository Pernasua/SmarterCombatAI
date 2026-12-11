using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// A loaded model folder: model.json, the observation schema the actor trained on and its weights,
    /// checked to belong together.
    /// </summary>
    /// <remarks>
    /// Loading verifies each file's size and SHA-256 against model.json, the schema against model.json's
    /// schema identity, and the weights against the network config and the schema
    /// (<see cref="ActorParameters.Bind"/>). Any failure is a <see cref="ModelFormatException"/> naming
    /// the file at fault.
    /// </remarks>
    public sealed class ModelFolder
    {
        public const string ManifestFileName = "model.json";

        private ModelFolder(string directory, ModelManifest manifest, ObservationSchema schema, ActorParameters actor)
        {
            Directory = directory;
            Manifest = manifest;
            Schema = schema;
            Actor = actor;
        }

        public string Directory { get; }

        public ModelManifest Manifest { get; }

        public ObservationSchema Schema { get; }

        public ActorParameters Actor { get; }

        /// <summary>Newest releases first. Older packages without a version sort last.</summary>
        internal static IEnumerable<(string FolderName, ModelManifest Manifest)> FindInstalled(string modelsDirectory,
            Action<string> reportFailure = null) =>
            ReadInstalled(modelsDirectory, reportFailure)
                .OrderByDescending(entry => entry.Manifest.ReleaseVersion)
                .ThenByDescending(entry => entry.Manifest.PackagedAt)
                .ThenBy(entry => entry.FolderName, StringComparer.Ordinal);

        private static IEnumerable<(string FolderName, ModelManifest Manifest)> ReadInstalled(string modelsDirectory,
            Action<string> reportFailure)
        {
            string[] directories;
            try
            {
                directories = System.IO.Directory.GetDirectories(modelsDirectory);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                reportFailure?.Invoke(e.Message);
                yield break;
            }

            foreach (string directory in directories)
            {
                string path = Path.Combine(directory, ModelFolder.ManifestFileName);
                if (!File.Exists(path))
                    continue;

                ModelManifest manifest;
                try
                {
                    manifest = ModelManifest.ReadFile(path);
                }
                catch (ModelFormatException e)
                {
                    reportFailure?.Invoke(e.Message);
                    continue;
                }
                yield return (Path.GetFileName(directory), manifest);
            }
        }

        internal static IEnumerable<ModelFolder> LoadCompatible(string modelsDirectory, ModelRuleset ruleset,
            Action<string> reportFailure)
        {
            foreach (var (name, manifest) in FindInstalled(modelsDirectory, reportFailure))
            {
                if (ModelRulesets.Refusal(manifest, ruleset) != null)
                    continue;

                ModelFolder model;
                try
                {
                    model = Load(Path.Combine(modelsDirectory, name), manifest);
                }
                catch (ModelFormatException e)
                {
                    reportFailure(e.Message);
                    continue;
                }
                yield return model;
            }
        }

        public static ModelFolder Load(string directory) =>
            Load(directory, ModelManifest.ReadFile(Path.Combine(directory, ManifestFileName)));

        private static ModelFolder Load(string directory, ModelManifest manifest)
        {
            string schemaPath = Path.Combine(directory, manifest.SchemaFile.File);
            byte[] schemaBytes = ReadVerified(schemaPath, manifest.SchemaFile);
            string schemaText;
            try
            {
                schemaText = new UTF8Encoding(false, true).GetString(schemaBytes);
            }
            catch (DecoderFallbackException e)
            {
                throw new ModelFormatException(schemaPath, "the schema is not UTF-8: " + e.Message, e);
            }

            ObservationSchema schema = ObservationSchema.Parse(schemaText, schemaPath);
            CheckIdentity(schemaPath, manifest.Schema, schema);

            string weightsPath = Path.Combine(directory, manifest.Weights.File);
            WeightFile weights = WeightFile.Read(ReadVerified(weightsPath, manifest.Weights), weightsPath);
            ActorParameters actor = ActorParameters.Bind(weights, manifest.Network, schema);
            if (actor.ParameterCount != manifest.ParameterCount)
            {
                throw new ModelFormatException(weightsPath, "the actor has " + actor.ParameterCount + " parameters, model.json says "
                    + manifest.ParameterCount);
            }

            return new ModelFolder(directory, manifest, schema, actor);
        }

        /// <summary>Loads a paired calibrated predictor, when included with the actor.</summary>
        public WinPredictor LoadWinPredictor()
        {
            ModelFileEntry entry = Manifest.ReadWinPredictor();
            if (entry == null)
            {
                return null;
            }

            string path = Path.Combine(Directory, entry.File);
            WeightFile weights = WeightFile.Read(ReadVerified(path, entry), path);
            return WinPredictor.Bind(weights, Manifest.ReadWinPredictorNetwork(), Schema);
        }

        /// <summary>Lower-case hex SHA-256 of the bytes.</summary>
        public static string Sha256Hex(byte[] bytes)
        {
            byte[] hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = sha.ComputeHash(bytes);
            }

            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
            {
                builder.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }

        private static byte[] ReadVerified(string path, ModelFileEntry entry)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException e)
            {
                throw new ModelFormatException(path, "cannot read the model folder's file: " + e.Message, e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new ModelFormatException(path, "cannot read the model folder's file: " + e.Message, e);
            }

            if (bytes.LongLength != entry.Bytes)
            {
                throw new ModelFormatException(path, bytes.LongLength + " bytes, but model.json says " + entry.Bytes);
            }

            string sha = Sha256Hex(bytes);
            if (sha != entry.Sha256)
            {
                throw new ModelFormatException(path, "SHA-256 " + sha + ", but model.json says " + entry.Sha256);
            }

            return bytes;
        }

        private static void CheckIdentity(string schemaPath, SchemaIdentity expected, ObservationSchema schema)
        {
            if (schema.Format != expected.Format || schema.Version != expected.Version || schema.FeatureSize != expected.FeatureSize
                || schema.TokenMaskSize != expected.TokenMaskSize || schema.ActionMaskSize != expected.ActionMaskSize)
            {
                throw new ModelFormatException(schemaPath, "the schema is " + Describe(schema.Format, schema.Version, schema.FeatureSize,
                    schema.TokenMaskSize, schema.ActionMaskSize) + ", but model.json names " + Describe(expected.Format, expected.Version,
                    expected.FeatureSize, expected.TokenMaskSize, expected.ActionMaskSize));
            }
        }

        private static string Describe(string format, int version, int features, int tokenMask, int actionMask)
        {
            return format + " (version " + version + ", " + features + " floats, " + tokenMask + " and " + actionMask + " mask bytes)";
        }
    }
}

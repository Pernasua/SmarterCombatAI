using System.IO;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.CombatExtended;
using SmarterCombatAI.Settings;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>Loads the newest usable actor for the active game's ruleset.</summary>
    public static class ModelHost
    {
        public static ModelFolder Model { get; private set; }

        public static ModelDecisionSource Source { get; private set; }

        public static string Status { get; private set; } = "No model loaded yet.";

        /// <summary>Another package failed to load during discovery or validation.</summary>
        public static bool StoodIn { get; private set; }

        public static string Tag
        {
            get
            {
                ModelManifest manifest = Model?.Manifest;
                if (manifest == null)
                    return "Brain unavailable";

                string game = manifest.Ruleset == ModelRuleset.CombatExtended ? "CE" : "Vanilla";
                return game + " " + (manifest.ReleaseVersion == null ? manifest.Name : "v" + manifest.ReleaseVersion);
            }
        }

        internal static string LoadSummary => Model == null ? "Model unavailable"
            : (StoodIn ? "Fallback: " : "") + Tag + " loaded";

        public static void Reload()
        {
            Source?.Dispose();
            Model = null;
            Source = null;
            StoodIn = false;
            ModelRuleset wanted = CeDetector.Ruleset;
            if (wanted == ModelRuleset.CombatExtended && !CeAttacks.Available)
            {
                Status = "Combat Extended is enabled but its combat API did not load. The game will control pawns.";
                Log.Warning("[SmarterCombatAI] " + Status);
                return;
            }

            string directory = Path.Combine(SmarterCombatAIMod.Instance.Content.RootDir, "Models");
            string firstFailure = null;
            void ReportFailure(string reason)
            {
                firstFailure ??= reason;
                Log.Warning("[SmarterCombatAI] " + reason);
            }

            foreach (ModelFolder model in ModelFolder.LoadCompatible(directory, wanted, ReportFailure))
            {
                ModelDecisionSource source = null;
                try
                {
                    source = new ModelDecisionSource(model);
                    source.WarmUp();
                    Source = source;
                }
                catch (SchemaBindingException e)
                {
                    ReportFailure(model.Manifest.Name + " cannot build its observation. " + e.Message);
                    continue;
                }
                finally
                {
                    if (Source == null)
                        source?.Dispose();
                }

                Model = model;
                StoodIn = firstFailure != null;
                Status = LoadSummary + " (" + model.Manifest.Name + ", " + model.Manifest.Schema.Name
                    + ", " + model.Manifest.ParameterCount.ToString("N0") + " parameters)."
                    + (StoodIn ? " A package failed to load. See the game log." : "");
                Log.Message("[SmarterCombatAI] " + Status);
                return;
            }

            Status = "No compatible " + ModelRulesets.DisplayName(wanted) + " model loaded. "
                + (firstFailure ?? "Check the mod's Models folder.");
            Log.Warning("[SmarterCombatAI] " + Status);
        }
    }

    [StaticConstructorOnStartup]
    internal static class ModelHostStartup
    {
        static ModelHostStartup()
        {
            ModelHost.Reload();
        }
    }
}

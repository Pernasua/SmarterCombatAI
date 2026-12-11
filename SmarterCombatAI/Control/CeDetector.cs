using SmarterCombatAI.Brain;
using SmarterCombatAI.CombatExtended;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// Says whether this game runs Combat Extended, and so which kind of model the mod has to load.
    /// It asks two things: whether the mod list holds CE's package id, and whether CE's own combat code
    /// is in the game. Either one means CE's rules are in force. The code check catches a fork or a
    /// copy under another package id, which the mod list alone would read as vanilla. Neither answer
    /// can change without a restart, so both are read once.
    /// </summary>
    public static class CeDetector
    {
        public const string PackageId = "CETeam.CombatExtended";

        /// <summary>The active mod list holds Combat Extended, with or without the Steam suffix on its id.</summary>
        public static bool Listed { get; } = ModLister.GetActiveModWithIdentifier(PackageId, ignorePostfix: true) != null;

        /// <summary>CE's projectile verb is loaded, the type every CE shot goes through.</summary>
        public static bool CodeLoaded { get; } = CeAttacks.CodeLoaded;

        public static bool Active => Listed || CodeLoaded;

        /// <summary>The ruleset a model must be labelled with to play this game.</summary>
        public static ModelRuleset Ruleset => Active ? ModelRuleset.CombatExtended : ModelRuleset.Vanilla;

        /// <summary>What was found, for the settings.</summary>
        public static string Summary
        {
            get
            {
                if (Listed && CodeLoaded)
                    return "Combat Extended detected. The mod loads a Combat Extended model.";
                if (CodeLoaded)
                    return "Combat Extended detected by its code, under a package id other than " + PackageId
                           + ". The mod loads a Combat Extended model.";
                if (Listed)
                    return "Combat Extended is in the mod list but its code did not load. No model can drive this game.";
                return "Combat Extended not detected. The mod loads a vanilla model.";
            }
        }
    }
}

using SmarterCombatAI.Brain;
using SmarterCombatAI.CombatExtended;
using Verse;

namespace SmarterCombatAI.Control
{
    public static class CeDetector
    {
        public const string PackageId = "CETeam.CombatExtended";

        internal static ICombatExtended Api { get; set; }

        public static bool Listed { get; } = ModLister.GetActiveModWithIdentifier(PackageId, ignorePostfix: true) != null;

        public static bool CodeLoaded => Api != null;

        public static bool Active => Listed || CodeLoaded;

        public static ModelRuleset Ruleset => Active ? ModelRuleset.CombatExtended : ModelRuleset.Vanilla;

        public static string Summary
        {
            get
            {
                if (CodeLoaded) return "Combat Extended detected. The mod loads a Combat Extended model.";
                if (Listed) return "The Combat Extended integration did not load. The game will control pawns.";
                return "Combat Extended not detected. The mod loads a vanilla model.";
            }
        }
    }
}

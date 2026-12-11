namespace SmarterCombatAI.Brain
{
    /// <summary>The combat rules a model trained under. A model only plays the game it trained for.</summary>
    public enum ModelRuleset { Vanilla, CombatExtended }

    /// <summary>The label model.json carries for each ruleset, and the rulesets of the schemas this mod knows.</summary>
    public static class ModelRulesets
    {
        public const string VanillaLabel = "vanilla";
        public const string CombatExtendedLabel = "combat_extended";

        /// <summary>The value of model.json's <c>ruleset</c> member.</summary>
        public static string Label(ModelRuleset ruleset) =>
            ruleset == ModelRuleset.CombatExtended ? CombatExtendedLabel : VanillaLabel;

        /// <summary>The ruleset as the menus name it.</summary>
        public static string DisplayName(ModelRuleset ruleset) =>
            ruleset == ModelRuleset.CombatExtended ? "Combat Extended" : "Vanilla";

        /// <summary>Why a model cannot play a game of the wanted ruleset, or null when it can.</summary>
        public static string Refusal(ModelManifest manifest, ModelRuleset wanted)
        {
            if (manifest.Ruleset != wanted)
            {
                return "The model " + manifest.Name + " is a " + DisplayName(manifest.Ruleset) + " model. This game "
                       + (wanted == ModelRuleset.CombatExtended ? "runs" : "does not run") + " Combat Extended.";
            }

            // These schemas include the Combat Extended observation and action contract.
            string schema = manifest.Schema.Name;
            if (wanted == ModelRuleset.CombatExtended && schema != "v4_ce" && schema != "v4_ce_power" && schema != "v4_ce_space"
                && schema != "v4_ce_mount" && schema != "v4_ce_gear")
            {
                return "The model " + manifest.Name + " uses " + schema
                    + ". Combat Extended requires v4_ce, v4_ce_power, v4_ce_space, v4_ce_mount, or v4_ce_gear.";
            }

            return null;
        }

        internal static bool TryParse(string label, out ModelRuleset ruleset)
        {
            ruleset = label == CombatExtendedLabel ? ModelRuleset.CombatExtended : ModelRuleset.Vanilla;
            return label == CombatExtendedLabel || label == VanillaLabel;
        }

        /// <summary>
        /// The ruleset of a schema the simulator has published, null for a name this mod has not seen.
        /// It is a list of names, not a pattern: a new schema is only as reliable as its label.
        /// </summary>
        internal static ModelRuleset? OfSchema(string schemaName)
        {
            switch (schemaName)
            {
                case "v1":
                case "v2":
                case "v4":
                case "v4_power":
                case "v4_space":
                case "v4_mount":
                case "v4_gear":
                    return ModelRuleset.Vanilla;
                case "v3_ce":
                case "v4_ce":
                case "v4_ce_power":
                case "v4_ce_space":
                case "v4_ce_mount":
                case "v4_ce_gear":
                    return ModelRuleset.CombatExtended;
                default:
                    return null;
            }
        }
    }
}

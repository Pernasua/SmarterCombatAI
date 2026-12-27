using RimWorld;
using Verse;

namespace SmarterCombatAI
{
    [DefOf]
    public static class ScaDefOf
    {
        public static ThinkTreeDef SCA_BrainControl;
        public static ScenarioDef SCA_DemoScenario;
        public static StorytellerDef SCA_DemoStoryteller;
        public static MapGeneratorDef SCA_DemoArena;
        [MayRequireOdyssey]
        public static MapGeneratorDef SCA_DemoOrbit;

        [MayRequireOdyssey]
        public static ThingDef OxygenPump;
        [MayRequire("vanillaexpanded.gravship")]
        public static ThingDef VGE_IndustrialOxygenPump;

        // These Core definitions have no field in the game's DefOf classes.
        public static StatDef MeleeArmorPenetration;
        public static StatDef MeleeWeapon_AverageArmorPenetration;
        public static PawnKindDef Warg;

        static ScaDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(ScaDefOf));
    }
}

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
        [MayRequireOdyssey]
        public static ThingDef Building_OutfitStand;

        [MayRequire(Control.CeDetector.PackageId)]
        public static ThingDef ArtilleryMarker;

        private const string Gravship = "vanillaexpanded.gravship";
        [MayRequire(Gravship)] public static ThingDef VGE_IndustrialOxygenPump;
        [MayRequire(Gravship)] public static ThingDef VGE_Astrofire;
        [MayRequire("oskarpotocki.vanillafactionsexpanded.core")] public static JobDef VEF_BeatCustomFire;

        private const string Insectoids = "oskarpotocki.vfe.insectoid2";
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_ChemfuelSpew;
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_LargeAcidSpew;
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_FlameSpew;
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_CreateSmallBurrow;
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_CreateMediumBurrow;
        [MayRequire(Insectoids)] public static AbilityDef VFEI2_CreateLargeBurrow;

        // These Core definitions have no field in the game's DefOf classes.
        public static StatDef MeleeArmorPenetration;
        public static StatDef MeleeWeapon_AverageArmorPenetration;
        public static PawnKindDef Warg;

        static ScaDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(ScaDefOf));
    }
}

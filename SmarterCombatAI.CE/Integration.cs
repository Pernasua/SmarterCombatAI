using CombatExtended;
using HarmonyLib;
using SmarterCombatAI.Control;
using SmarterCombatAI.Replay;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    // RimWorld creates mods before it runs the model host's startup constructor.
    public sealed class CeIntegration : Mod
    {
        public CeIntegration(ModContentPack content) : base(content)
        {
            new Harmony("smartercombatai.ce").PatchAll(typeof(CeIntegration).Assembly);
            CeDetector.Api = new CombatExtendedAdapter();
        }
    }

    [HarmonyPatch(typeof(SuppressionUtility), nameof(SuppressionUtility.GetRunForCoverJob))]
    internal static class CoverJobPatch
    {
        private static bool Prefix(Pawn pawn) => BrainControl.StateOf(pawn)?.Controlled != true;
    }

    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Launch), typeof(Thing), typeof(Vector2), typeof(Thing))]
    internal static class ProjectilePatch
    {
        private static void Postfix(ProjectileCE __instance, Thing launcher) =>
            ReplayHooks.RecordCeProjectile(__instance, launcher, __instance.intendedTarget);
    }

    [HarmonyPatch(typeof(Building_TurretGunCE), nameof(Building_TurretGunCE.Tick))]
    internal static class TurretTickPatch
    {
        private static void Prefix() => Patch_TurretForcedTarget.TickPrefix();
        private static void Finalizer() => Patch_TurretForcedTarget.TickFinalizer();
    }

    [HarmonyPatch(typeof(Building_TurretGunCE), "CanSetForcedTarget", MethodType.Getter)]
    internal static class ForcedTargetPatch
    {
        private static void Postfix(Building_TurretGunCE __instance, ref bool __result) =>
            Patch_TurretForcedTarget.CanSetForcedTargetPostfix(__instance, ref __result);
    }
}

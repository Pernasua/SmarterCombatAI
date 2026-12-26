using HarmonyLib;
using SmarterCombatAI.Observation;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    /// <summary>Keep the map caches in sync with changes to RimWorld's grids.</summary>
    [HarmonyPatch]
    internal static class MapPatches
    {
        // Moving or rotating a thing changes grid membership without spawning it again.
        [HarmonyPostfix, HarmonyPatch(typeof(CoverGrid), nameof(CoverGrid.Register))]
        private static void CoverAdded(Map ___map, Thing t) => MapGeometryMirror.OnCoverChanged(___map, t);

        [HarmonyPostfix, HarmonyPatch(typeof(CoverGrid), nameof(CoverGrid.DeRegister))]
        private static void CoverRemoved(Map ___map, Thing t) => MapGeometryMirror.OnCoverChanged(___map, t);

        [HarmonyPostfix, HarmonyPatch(typeof(ThingGrid), nameof(ThingGrid.Register))]
        private static void ThingAdded(Map ___map, Thing t) => ThingChanged(___map, t);

        [HarmonyPostfix, HarmonyPatch(typeof(ThingGrid), nameof(ThingGrid.Deregister))]
        private static void ThingRemoved(Map ___map, Thing t) => ThingChanged(___map, t);

        private static void ThingChanged(Map map, Thing thing)
        {
            MapBuildingCache.OnThingGridChanged(map, thing.def);
            MapGeometryMirror.OnNonStandableThingChanged(map, thing);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PathGrid), nameof(PathGrid.RecalculatePerceivedPathCostAt),
            new[] { typeof(IntVec3), typeof(bool) }, new[] { ArgumentType.Normal, ArgumentType.Ref })]
        private static void PathCostChanged(PathGrid __instance) => MapGeometryMirror.OnPathGridChanged(__instance.map);

        [HarmonyPostfix, HarmonyPatch(typeof(PathGrid), nameof(PathGrid.ReEnableIncrementalDirtying))]
        private static void PathGridRebuilt(PathGrid __instance) => MapGeometryMirror.OnPathGridChanged(__instance.map);

        [HarmonyPostfix, HarmonyPatch(typeof(AvoidGrid), nameof(AvoidGrid.Regenerate))]
        private static void AvoidGridRebuilt(AvoidGrid __instance) => MapGeometryMirror.OnAvoidGridChanged(__instance.map);

        // A route can be shared by several pawns, even when the game clears one pawn's cache.
        [HarmonyPostfix, HarmonyPatch(typeof(Reachability), nameof(Reachability.ClearCache))]
        private static void RoutesCleared(Map ___map) => ClearRoutes(___map);

        [HarmonyPostfix, HarmonyPatch(typeof(Reachability), nameof(Reachability.ClearCacheFor))]
        private static void PawnRoutesCleared(Map ___map) => ClearRoutes(___map);

        [HarmonyPostfix, HarmonyPatch(typeof(Reachability), nameof(Reachability.ClearCacheForHostile))]
        private static void HostileRoutesCleared(Map ___map) => ClearRoutes(___map);

        private static void ClearRoutes(Map map) => MapGeometryMirror.TryGet(map)?.Reachability.Clear();
    }
}

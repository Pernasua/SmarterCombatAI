using RimWorld;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal static class CeCover
    {
        internal static bool Embrasure(Thing thing) =>
            thing?.def.passability == Traversability.Impassable && thing.def.Fillage == FillCategory.Partial;

        internal static float CoverHeight(Thing thing)
        {
            if (thing == null || thing is Building_Door door && door.Open) return 0f;
            return thing.def.Fillage == FillCategory.Full ? 2f : thing.def.fillPercent;
        }
    }
}

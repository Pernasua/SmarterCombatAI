using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.Sound;

namespace SmarterCombatAI.Observation
{
    internal static class CombatFires
    {
        // Vanilla Gravship Expanded uses a separate attachment and the framework's firefighting job.
        public static List<Thing> Astrofires(Map map) =>
            ScaDefOf.VGE_Astrofire == null ? null : map.listerThings.ThingsOfDef(ScaDefOf.VGE_Astrofire);

        public static bool Any(Map map) =>
            map.listerThings.ThingsInGroup(ThingRequestGroup.Fire).Count > 0 || Astrofires(map)?.Count > 0;

        public static bool TryGetSize(Thing thing, out float size)
        {
            if ((thing is Fire || thing.def == ScaDefOf.VGE_Astrofire) && thing is ISizeReporter fire)
            {
                size = fire.CurrentSize();
                return true;
            }

            size = 0;
            return false;
        }

        public static bool IsBurning(Thing thing)
        {
            if (thing.IsBurning())
                return true;
            if (!thing.Spawned || Astrofires(thing.Map) is not { Count: > 0 })
                return false;

            foreach (IntVec3 cell in thing.OccupiedRect())
            {
                if (cell.GetFirstThing(thing.Map, ScaDefOf.VGE_Astrofire) is AttachableThing { parent: null })
                    return true;
            }

            return false;
        }

        public static Thing AttachedTo(Pawn pawn)
        {
            CompAttachBase attachments = pawn.GetComp<CompAttachBase>();
            if (attachments == null)
                return null;

            Thing fire = attachments.GetAttachment(ThingDefOf.Fire);
            return fire ?? (ScaDefOf.VGE_Astrofire == null ? null : attachments.GetAttachment(ScaDefOf.VGE_Astrofire));
        }

        public static JobDef BeatJob(Thing fire) =>
            fire.def == ScaDefOf.VGE_Astrofire ? ScaDefOf.VEF_BeatCustomFire : JobDefOf.BeatFire;

        public static bool IsBeatJob(JobDef job) => job == JobDefOf.BeatFire || job == ScaDefOf.VEF_BeatCustomFire;
    }
}

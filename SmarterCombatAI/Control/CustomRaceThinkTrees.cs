using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    [StaticConstructorOnStartup]
    internal static class CustomRaceThinkTrees
    {
        private const string BrainTag = "Humanlike_PostMentalState";

        static CustomRaceThinkTrees()
        {
            var trees = new HashSet<ThinkTreeDef>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.race?.Humanlike == true && def.race.thinkTreeMain != null)
                    trees.Add(def.race.thinkTreeMain);
            }

            foreach (ThinkTreeDef tree in trees.OrderBy(def => def.defName, StringComparer.Ordinal))
            {
                if (Attach(tree)) Log.Message("[SmarterCombatAI] Added the combat hook to " + tree.defName);
            }
        }

        internal static bool Attach(ThinkTreeDef tree)
        {
            ThinkNode root = tree.thinkRoot;
            if (root == null || root.ThisAndChildrenRecursive.Any(node =>
                node is ThinkNode_ConditionalBrainControlled ||
                node is ThinkNode_SubtreesByTag tag && tag.insertTag == BrainTag))
                return false;

            // Prefer the same point as the Humanlike def, just above drafted jobs.
            ThinkNode_Priority branch = root.ThisAndChildrenRecursive.OfType<ThinkNode_Priority>()
                .FirstOrDefault(node => node.subNodes.Any(child => child is ThinkNode_ConditionalDrafted));
            branch ??= root as ThinkNode_Priority;
            if (branch == null) return false;

            int index = ThinkTreePlacement.AfterEmergencies(branch.subNodes.Select(child =>
                child is ThinkNode_ConditionalDrafted ? nameof(ThinkNode_ConditionalDrafted) : child.GetType().Name));

            var hook = new ThinkNode_SubtreesByTag { insertTag = BrainTag, parent = branch };
            ThinkTreeKeyAssigner.AssignSingleKey(hook, GenText.StableStringHash(tree.defName + BrainTag));
            branch.subNodes.Insert(index, hook);
            return true;
        }
    }
}

using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Control;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Interface
{
    [StaticConstructorOnStartup]
    internal static class PawnInspectTabs
    {
        static PawnInspectTabs()
        {
            InspectTabBase tab = InspectTabManager.GetSharedInstance(typeof(ITab_Pawn_SCA));
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (!Coverage.TrackedRace(def))
                {
                    continue;
                }

                if (def.inspectorTabsResolved == null)
                {
                    def.inspectorTabsResolved = new List<InspectTabBase>();
                }

                if (!def.inspectorTabsResolved.Contains(tab))
                {
                    def.inspectorTabsResolved.Add(tab);
                }
            }
        }
    }

    /// <summary>The pinned window takes the tab's place until the player unpins it.</summary>
    public sealed class ITab_Pawn_SCA : ITab
    {
        public ITab_Pawn_SCA()
        {
            size = new Vector2(TacticsPanel.Width, 0f);
            labelKey = "SCAPawnTab";
        }

        public override bool IsVisible => SelPawn != null && Coverage.TrackedRace(SelPawn.def) && !TacticsPinWindow.Pinned;

        public override void OnOpen() => TacticsPanel.Shared.Show(SelPawn, reset: true);

        public override void TabUpdate() => TacticsPanel.Shared.Show(SelPawn, reset: false);

        public override void Notify_ClearingAllMapsMemory() => TacticsPanel.Shared.Clear();

        protected override void UpdateSize() => size.y = TacticsPanel.Shared.Height(PaneTopY - 35f);

        protected override void FillTab()
        {
            if (TacticsPanel.Shared.Pawn != SelPawn)
                TabUpdate();
            TacticsPanel.Shared.Draw(new Rect(0f, 0f, size.x, size.y));
        }
    }
}

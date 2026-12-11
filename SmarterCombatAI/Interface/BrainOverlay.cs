using System.Collections.Generic;
using System.Globalization;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Control;
using SmarterCombatAI.Settings;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Interface
{
    /// <summary>
    /// The debug overlay: above each pawn the brain drives on the shown map, its last action, and
    /// a line to that action's target (red for an attack, yellow for a move, cyan for a use).
    /// </summary>
    public sealed class BrainOverlay : MapComponent
    {
        public BrainOverlay(Map map) : base(map)
        {
        }

        public override void MapComponentUpdate()
        {
            if (!SmarterCombatAIMod.Settings.DebugOverlay || Find.CurrentMap != map || BrainDirector.Instance == null)
            {
                return;
            }

            IReadOnlyList<BrainPawnState> driven = BrainDirector.Instance.ControlledPawns;
            for (int i = 0; i < driven.Count; i++)
            {
                Pawn pawn = driven[i].Pawn;
                if (pawn.Map != map || !pawn.Spawned)
                {
                    continue;
                }

                BrainDecision decision = driven[i].LastDecision;
                switch (decision.Kind)
                {
                    case ActionKind.Move:
                        GenDraw.DrawLineBetween(pawn.DrawPos, decision.Cell.ToVector3Shifted(), SimpleColor.Yellow);
                        break;
                    case ActionKind.Attack:
                        if (decision.Target.IsValid)
                        {
                            GenDraw.DrawLineBetween(pawn.DrawPos, TargetPos(decision.Target), SimpleColor.Red);
                        }

                        break;
                    case ActionKind.UseAbility:
                        if (decision.Target.IsValid)
                        {
                            GenDraw.DrawLineBetween(pawn.DrawPos, TargetPos(decision.Target), SimpleColor.Cyan);
                        }

                        break;
                }
            }
        }

        public override void MapComponentOnGUI()
        {
            if (!SmarterCombatAIMod.Settings.DebugOverlay || Event.current.type != EventType.Repaint || Find.CurrentMap != map
                || BrainDirector.Instance == null)
            {
                return;
            }

            IReadOnlyList<BrainPawnState> driven = BrainDirector.Instance.ControlledPawns;
            int tick = Find.TickManager.TicksGame;
            for (int i = 0; i < driven.Count; i++)
            {
                BrainPawnState state = driven[i];
                Pawn pawn = state.Pawn;
                if (pawn.Map != map || !pawn.Spawned)
                {
                    continue;
                }

                string age = state.LastDecisionTick < 0 ? "" : " (" + (tick - state.LastDecisionTick).ToString(CultureInfo.InvariantCulture) + "t)";
                string text = "brain: " + (state.LastDecisionTick < 0 ? "taken" : state.LastDecision.ToString()) + age;
                Vector2 at = GenMapUI.LabelDrawPosFor(pawn, -0.6f);
                GenMapUI.DrawThingLabel(at, text, new Color(1f, 0.85f, 0.4f));
            }
        }

        private static Vector3 TargetPos(LocalTargetInfo target) => target.HasThing ? target.Thing.DrawPos : target.Cell.ToVector3Shifted();
    }

    /// <summary>The budget readout on screen: the brain's milliseconds per tick by part, decisions per second and the worst tick.</summary>
    public static class BudgetReadout
    {
        public static string Describe(BrainDirector director)
        {
            BudgetReport r = director.Meter.Read();
            return director.ControlledPawns.Count + " controlled  ·  " + director.SourceStatus + "\n"
                   + Ms(r.TotalMsPerTick) + " ms/tick across " + r.TicksMeasured + " ticks  ·  Control " + Ms(r.ControlMsPerTick)
                   + "  ·  Inputs " + Ms(r.InputsMsPerTick) + "  ·  Inference " + Ms(r.ForwardMsPerTick) + "  ·  Jobs " + Ms(r.JobsMsPerTick) + "\n"
                   + r.DecisionsPerSecond.ToString("0.0", CultureInfo.InvariantCulture) + " decisions/s  ·  Worst "
                   + Ms(r.WorstTickMs) + " ms at tick " + r.WorstTick + "  ·  All-time " + Ms(r.AllTimeWorstTickMs) + " ms at tick " + r.AllTimeWorstTick;
        }

        public static void Draw(BrainDirector director)
        {
            string text = Describe(director);
            var rect = new Rect(10f, 120f, 640f, 64f);
            Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.6f));
            Text.Font = GameFont.Tiny;
            Widgets.Label(rect.ContractedBy(4f), text);
            Text.Font = GameFont.Small;
        }

        private static string Ms(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    }
}

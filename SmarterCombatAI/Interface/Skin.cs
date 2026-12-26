using UnityEngine;
using Verse;

namespace SmarterCombatAI.Interface
{
    /// <summary>The colours and the few drawn parts the settings window and the Tactics tab share.</summary>
    internal static class Skin
    {
        internal static readonly Color Teal = new Color(0.36f, 0.82f, 0.78f);
        internal static readonly Color Selected = new Color(0.12f, 0.26f, 0.25f);
        internal static readonly Color Amber = new Color(0.98f, 0.72f, 0.42f);
        internal static readonly Color Soft = new Color(0.72f, 0.75f, 0.77f);
        internal static readonly Color Ink = new Color(0.10f, 0.13f, 0.14f);
        internal static readonly Color Card = new Color(0.17f, 0.19f, 0.20f);
        internal static readonly Color Track = new Color(0.25f, 0.28f, 0.29f);

        private const float StripeWidth = 4f;

        /// <summary>A card with a stripe of the given colour down its left edge.</summary>
        internal static void StripedCard(Rect rect, Color stripe)
        {
            Widgets.DrawBoxSolid(rect, Card);
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, StripeWidth, rect.height), stripe);
        }

        /// <summary>A small heading in the soft colour.</summary>
        internal static void Caption(Rect rect, string text)
        {
            using (new TextBlock(GameFont.Tiny, TextAnchor.MiddleLeft, newColor: Soft))
                Widgets.Label(rect, text);
        }

        /// <summary>A small label on a solid block of colour.</summary>
        internal static void Pill(Rect rect, string text, Color fill, Color textColor)
        {
            Widgets.DrawBoxSolid(rect, fill);
            using (new TextBlock(TextAnchor.MiddleCenter, textColor))
                Widgets.Label(rect, text);
        }

        /// <summary>A track filled from the left to the given share.</summary>
        internal static void Bar(Rect rect, float share, Color fill, Color? track = null)
        {
            Widgets.DrawBoxSolid(rect, track ?? Track);
            rect.width *= Mathf.Clamp01(share);
            Widgets.DrawBoxSolid(rect, fill);
        }

        /// <summary>A row of exclusive choices drawn as buttons, the chosen one highlighted; returns the choice.</summary>
        internal static int Segmented(Rect rect, string[] labels, int current, float gap = 4f)
        {
            float width = (rect.width - (labels.Length - 1) * gap) / labels.Length;
            int chosen = current;
            for (int i = 0; i < labels.Length; i++)
            {
                var cell = new Rect(rect.x + i * (width + gap), rect.y, width, rect.height);
                bool active = i == current;
                Widgets.DrawBoxSolid(cell, active ? Selected : Card);
                Widgets.DrawHighlightIfMouseover(cell);
                if (active)
                    Widgets.DrawBoxSolid(new Rect(cell.x, cell.yMax - 3f, width, 3f), Teal);
                using (new TextBlock(GameFont.Small, TextAnchor.MiddleCenter, false, active ? Teal : Color.white))
                    Widgets.Label(cell, labels[i].Truncate(width - 4f));
                if (Widgets.ButtonInvisible(cell))
                    chosen = i;
            }
            return chosen;
        }
    }
}

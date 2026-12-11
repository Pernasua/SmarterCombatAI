using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Interface;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Demos
{
    /// <summary>Caches a small map of each demo and draws its starting positions.</summary>
    internal sealed class ScenePreview
    {
        internal const float Height = 224f;
        private const float Pad = 10f;
        private const float LegendWidth = 118f;
        private static readonly Dictionary<DemoScene, ScenePreview> Made = new Dictionary<DemoScene, ScenePreview>();

        /// <summary>One colour for each <see cref="PreviewCell"/>, in its order.</summary>
        private static readonly Color32[] Palette =
        {
            new Color32(96, 86, 62, 255), new Color32(170, 154, 114, 255), new Color32(78, 64, 44, 255),
            new Color32(122, 116, 102, 255), new Color32(140, 140, 136, 255), new Color32(150, 114, 70, 255),
            new Color32(196, 202, 202, 255), new Color32(86, 142, 168, 255), new Color32(40, 84, 124, 255),
            new Color32(240, 150, 40, 255), new Color32(150, 190, 90, 255), new Color32(52, 104, 52, 255),
            new Color32(176, 158, 112, 255), new Color32(220, 40, 40, 255), new Color32(230, 70, 46, 255),
            new Color32(214, 168, 96, 255), new Color32(66, 62, 58, 255), new Color32(24, 26, 28, 255),
        };
        private static Texture2D dot;

        private readonly Texture2D map;
        private readonly string size;
        private readonly List<BlueprintCell> defenders = new List<BlueprintCell>();
        private readonly List<BlueprintCell> attackers = new List<BlueprintCell>();
        private int shownSquadSize;

        private ScenePreview(int width, int height, PreviewCell[] cells)
        {
            size = width + " × " + height + " cells";
            map = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[cells.Length];
            for (int i = 0; i < cells.Length; i++)
                pixels[i] = Palette[(int)cells[i]];
            map.SetPixels32(pixels);
            map.Apply(false, true);
        }

        internal static ScenePreview For(DemoScene scene)
        {
            if (Made.TryGetValue(scene, out ScenePreview preview))
                return preview;

            if (scene.UsesBlueprint)
            {
                DemoMapBlueprint blueprint = DemoMapBlueprint.LoadEmbedded(scene.blueprint);
                preview = new ScenePreview(blueprint.Width, blueprint.Height, DemoMapPreview.Cells(blueprint));
                int garrison = Mathf.Min(DemoTeams.TeamSize(scene.arena, false), blueprint.DefenderCells.Count);
                for (int i = 0; i < garrison; i++)
                    preview.defenders.Add(blueprint.DefenderCells[i]);

                // A manhunter pack rolls its size at launch. Show its arrival point.
                int party = scene.IsManhunter ? 1 : DemoTeams.TeamSize(scene.arena, true);
                IReadOnlyList<string> edges = blueprint.AttackerEdges.Count > 0 ? blueprint.AttackerEdges : new[] { "west" };
                foreach (string edge in edges)
                {
                    for (int i = 0; i < party; i++)
                        preview.attackers.Add(blueprint.AttackerStart(edge, i, party));
                }
            }
            else
            {
                DemoPreviewLayout layout;
                if (scene.UsesPrefab)
                {
                    PrefabDef prefab = DefDatabase<PrefabDef>.GetNamedSilentFail(scene.prefab);
                    if (prefab == null)
                        return null;
                    layout = DemoPreviewLayout.ForPrefab(prefab);
                }
                else
                {
                    layout = DemoTerrain.PreviewArena(scene.arena);
                }
                preview = new ScenePreview(layout.Bounds.Width, layout.Bounds.Height, layout.Cells);
            }

            Made.Add(scene, preview);
            return preview;
        }

        internal void Draw(Rect band, DemoScene scene, int squadSize)
        {
            if (!scene.UsesBlueprint && !scene.UsesPrefab && shownSquadSize != squadSize)
            {
                shownSquadSize = squadSize;
                FillStartingPositions(attackers, scene, squadSize, true);
                FillStartingPositions(defenders, scene, squadSize, false);
            }

            Widgets.DrawBoxSolid(band, Skin.Card);
            float mapWidth = band.width - LegendWidth - Pad * 3f;
            float mapHeight = band.height - Pad * 2f;
            float scale = Mathf.Min(mapWidth / map.width, mapHeight / map.height);
            if (scale >= 1f)
                scale = Mathf.Floor(scale);
            var drawn = new Rect(band.x + Pad + (mapWidth - map.width * scale) / 2f,
                band.y + Pad + (mapHeight - map.height * scale) / 2f, map.width * scale, map.height * scale);
            GUI.DrawTexture(drawn, map);

            float spot = Mathf.Max(6f, scale + 3f);
            Dots(drawn, scale, spot, attackers, DemoScene.AttackerColor);
            Dots(drawn, scale, spot, defenders, DemoScene.DefenderColor);

            float x = band.xMax - LegendWidth - Pad;
            Skin.Caption(new Rect(x, band.y + Pad, LegendWidth, 22f), size);
            using (new TextBlock(GameFont.Small, TextAnchor.MiddleLeft, false))
            {
                if (attackers.Count > 0)
                    Key(x, band.y + Pad + 32f, LegendWidth, DemoScene.AttackerColor, "Attackers");
                if (defenders.Count > 0)
                    Key(x, band.y + Pad + 54f, LegendWidth, DemoScene.DefenderColor, "Defenders");
            }
        }

        private void FillStartingPositions(List<BlueprintCell> side, DemoScene scene, int squadSize, bool attacks)
        {
            side.Clear();
            int count = scene.arena == DemoArena.Crucible ? squadSize
                : attacks && scene.IsManhunter ? 1 : DemoTeams.TeamSize(scene.arena, attacks);
            for (int i = 0; i < count; i++)
            {
                IntVec3 offset = DemoTeams.SpawnOffset(scene.arena, attacks, i, count);
                side.Add(new BlueprintCell(map.width / 2 + offset.x, map.height / 2 + offset.z));
            }
        }

        private static void Key(float x, float y, float width, Color color, string label)
        {
            Dot(new Vector2(x + 6f, y + 11f), 10f, color);
            Widgets.Label(new Rect(x + 20f, y, width - 20f, 22f), label);
        }

        private static void Dots(Rect drawn, float scale, float spot, List<BlueprintCell> cells, Color color)
        {
            foreach (BlueprintCell cell in cells)
                Dot(new Vector2(drawn.x + (cell.X + 0.5f) * scale, drawn.yMax - (cell.Z + 0.5f) * scale), spot, color);
        }

        private static void Dot(Vector2 center, float spot, Color color)
        {
            if (dot == null)
                dot = MakeDot();
            Color before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - spot / 2f, center.y - spot / 2f, spot, spot), dot);
            GUI.color = before;
        }

        /// <summary>A white disc with a dark rim, so a dot shows on light floor and on dark rock alike.</summary>
        private static Texture2D MakeDot()
        {
            const int side = 32;
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[side * side];
            for (int i = 0; i < pixels.Length; i++)
            {
                float dx = i % side + 0.5f - side / 2f;
                float dy = i / side + 0.5f - side / 2f;
                float reach = Mathf.Sqrt(dx * dx + dy * dy) / (side / 2f);
                byte shade = reach < 0.7f ? (byte)255 : (byte)20;
                byte alpha = (byte)(255f * Mathf.Clamp01((1f - reach) * side / 2f));
                pixels[i] = new Color32(shade, shade, shade, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }
}

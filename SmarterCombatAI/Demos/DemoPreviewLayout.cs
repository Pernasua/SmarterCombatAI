using RimWorld;
using SmarterCombatAI.Brain;
using Verse;

namespace SmarterCombatAI.Demos
{
    /// <summary>Records the arena's layout without generating a map or spawning things.</summary>
    internal sealed class DemoPreviewLayout
    {
        internal DemoPreviewLayout(CellRect bounds, PreviewCell[] cells = null)
        {
            Bounds = bounds;
            Cells = cells ?? new PreviewCell[bounds.Width * bounds.Height];
        }

        internal CellRect Bounds { get; }
        internal PreviewCell[] Cells { get; }

        internal void AddTerrain(IntVec3 cell, TerrainDef def)
        {
            if (Bounds.Contains(cell))
                Cells[Index(cell)] = DemoMapPreview.Ground(def.defName);
        }

        internal void AddThing(IntVec3 position, ThingDef def, Rot4 rotation)
        {
            if (def == ThingDefOf.HiddenConduit)
                return;
            PreviewCell? kind = DemoMapPreview.Built(def.defName);
            if (kind == null && def.category == ThingCategory.Building)
            {
                kind = def.IsDoor ? PreviewCell.Door
                    : def.building?.IsTurret == true ? PreviewCell.Turret
                    : def.building?.isNaturalRock == true ? PreviewCell.Rock
                    : def.passability == Traversability.Impassable ? PreviewCell.Wall
                    : PreviewCell.Cover;
            }
            if (!kind.HasValue)
                return;

            if (!def.rotatable)
                rotation = def.defaultPlacingRot;
            foreach (IntVec3 cell in GenAdj.OccupiedRect(position, rotation, def.size))
            {
                if (Bounds.Contains(cell) && kind.Value > Cells[Index(cell)])
                    Cells[Index(cell)] = kind.Value;
            }
        }

        internal static DemoPreviewLayout ForPrefab(PrefabDef prefab)
        {
            Rot4 rotation = PrefabUtility.ValidateRotation(prefab, Rot4.North);
            var layout = new DemoPreviewLayout(GenAdj.OccupiedRect(IntVec3.Zero, rotation, prefab.size));
            layout.AddPrefabTerrain(prefab, IntVec3.Zero, rotation);
            foreach (var (thing, position, rotationInMap) in PrefabUtility.GetThings(prefab, IntVec3.Zero, rotation))
            {
                if (thing.chance > 0f)
                    layout.AddThing(position, thing.def, rotationInMap);
            }
            return layout;
        }

        private void AddPrefabTerrain(PrefabDef prefab, IntVec3 center, Rot4 rotation)
        {
            rotation = PrefabUtility.ValidateRotation(prefab, rotation);
            IntVec3 root = PrefabUtility.GetRoot(prefab, center, rotation);
            foreach (var (tile, position) in prefab.GetTerrain())
            {
                if (tile.chance > 0f)
                    AddTerrain(root + PrefabUtility.GetAdjustedLocalPosition(position, rotation), tile.def);
            }
            foreach (var (sub, position) in prefab.GetPrefabs())
            {
                if (sub.chance > 0f)
                    AddPrefabTerrain(sub.def, root + PrefabUtility.GetAdjustedPrefabLocalPosition(sub, rotation, position),
                        rotation.Rotated(sub.relativeRotation));
            }
        }

        private int Index(IntVec3 cell) => (cell.z - Bounds.minZ) * Bounds.Width + cell.x - Bounds.minX;
    }
}

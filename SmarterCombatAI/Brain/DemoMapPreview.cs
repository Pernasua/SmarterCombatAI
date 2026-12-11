namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// What a cell is in the launcher's map preview. Ground kinds come first; the built and grown kinds follow in the
    /// order they win a cell, so a wall over a conduit reads as a wall.
    /// </summary>
    internal enum PreviewCell : byte
    {
        Soil, Sand, RichSoil, Gravel, Floor, WoodFloor, LightFloor, ShallowWater, DeepWater,
        Conduit, Crop, Tree, Cover, Trap, Turret, Door, Rock, Wall,
    }

    /// <summary>Reduces a blueprint to one kind per cell, for a picture small enough to sit beside the scene's description.</summary>
    internal static class DemoMapPreview
    {
        /// <summary>One kind per cell, row by row from the south-west corner: the cell (x, z) is at z * Width + x.</summary>
        internal static PreviewCell[] Cells(DemoMapBlueprint blueprint)
        {
            var cells = new PreviewCell[blueprint.Width * blueprint.Height];
            PreviewCell ground = Ground(blueprint.DefaultTerrain);
            for (int i = 0; i < cells.Length; i++)
                cells[i] = ground;
            foreach (BlueprintCellDef terrain in blueprint.Terrain)
                cells[terrain.Z * blueprint.Width + terrain.X] = Ground(terrain.DefName);
            foreach (BlueprintThing thing in blueprint.Things)
            {
                PreviewCell? kind = Built(thing.DefName);
                int at = thing.Z * blueprint.Width + thing.X;
                if (kind > cells[at])
                    cells[at] = kind.Value;
            }
            return cells;
        }

        internal static PreviewCell Ground(string terrain)
        {
            switch (terrain)
            {
                case "Soil": return PreviewCell.Soil;
                case "Sand": return PreviewCell.Sand;
                case "SoilRich": return PreviewCell.RichSoil;
                case "Gravel": return PreviewCell.Gravel;
                case "WaterShallow": return PreviewCell.ShallowWater;
                case "WaterDeep": return PreviewCell.DeepWater;
                case "WoodPlankFloor": return PreviewCell.WoodFloor;
                case "SterileTile":
                case "MetalTile": return PreviewCell.LightFloor;
                default: return PreviewCell.Floor;
            }
        }

        /// <summary>The kind a thing gives its cell, or null for furniture, items and wiring inside the walls.</summary>
        internal static PreviewCell? Built(string thing)
        {
            switch (thing)
            {
                case "Wall": return PreviewCell.Wall;
                case "Door":
                case "Autodoor": return PreviewCell.Door;
                case "Granite":
                case "Slate":
                case "Sandstone":
                case "Limestone":
                case "Marble": return PreviewCell.Rock;
                case "Sandbags":
                case "Barricade": return PreviewCell.Cover;
                case "TrapSpike": return PreviewCell.Trap;
                case "PowerConduit": return PreviewCell.Conduit;
            }

            if (thing.StartsWith("Turret_", System.StringComparison.Ordinal))
                return PreviewCell.Turret;
            if (thing.StartsWith("Chunk", System.StringComparison.Ordinal))
                return PreviewCell.Cover;
            if (thing.StartsWith("Plant_Tree", System.StringComparison.Ordinal))
                return PreviewCell.Tree;
            if (thing.StartsWith("Plant_", System.StringComparison.Ordinal))
                return PreviewCell.Crop;
            return null;
        }
    }
}

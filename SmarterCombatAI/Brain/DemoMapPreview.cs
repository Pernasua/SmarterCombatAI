using System;

namespace SmarterCombatAI.Brain
{
    /// <summary>Ground comes first. The later kinds win a shared cell, so a wall hides its conduit.</summary>
    internal enum PreviewCell : byte
    {
        Soil, Sand, RichSoil, Gravel, Floor, WoodFloor, LightFloor, ShallowWater, DeepWater,
        Grass, Marsh, Dirt, Ice, Basalt, Lava, Space, Deck, Bridge, Gold, Slate,
        Conduit, Crop, Tree, Cover, Trap, Turret, Door, Rock, Wall,
    }

    internal static class DemoMapPreview
    {
        /// <summary>One kind per cell, row by row from the south-west corner.</summary>
        internal static PreviewCell[] Cells(DemoMapBlueprint blueprint)
        {
            var cells = new PreviewCell[blueprint.Width * blueprint.Height];
            Array.Fill(cells, Ground(blueprint.DefaultTerrain));
            foreach (BlueprintCellDef foundation in blueprint.Foundations)
                if (foundation.DefName == "Substructure")
                    cells[foundation.Z * blueprint.Width + foundation.X] = PreviewCell.Deck;
            foreach (BlueprintCellDef terrain in blueprint.Terrain)
                cells[terrain.Z * blueprint.Width + terrain.X] = Ground(terrain.DefName);
            foreach (BlueprintCellDef foundation in blueprint.Foundations)
                if (foundation.DefName == "Bridge")
                    cells[foundation.Z * blueprint.Width + foundation.X] = PreviewCell.Bridge;
            foreach (BlueprintThing thing in blueprint.Things)
            {
                PreviewCell? kind = Built(thing.DefName);
                int at = thing.Z * blueprint.Width + thing.X;
                if (kind > cells[at])
                    cells[at] = kind.Value;
            }
            return cells;
        }

        internal static PreviewCell Ground(string terrain) => terrain switch
        {
            "Soil" => PreviewCell.Soil,
            "Sand" or "SoftSand" or "DryLakeBed" => PreviewCell.Sand,
            "SoilRich" => PreviewCell.RichSoil,
            "Gravel" => PreviewCell.Gravel,
            "WaterShallow" => PreviewCell.ShallowWater,
            "WaterDeep" => PreviewCell.DeepWater,
            "WoodPlankFloor" => PreviewCell.WoodFloor,
            "SterileTile" or "MetalTile" or "SilverTile" or "FineTileMarble" or "TileMarble" => PreviewCell.LightFloor,
            "GrasslandSoil" or "MossyTerrain" => PreviewCell.Grass,
            "MarshyTerrain" or "Mud" => PreviewCell.Marsh,
            "PackedDirt" or "Riverbank" => PreviewCell.Dirt,
            "Ice" => PreviewCell.Ice,
            "VolcanicRock" or "VolcanicRock_Smooth" => PreviewCell.Basalt,
            "LavaDeep" => PreviewCell.Lava,
            "Space" => PreviewCell.Space,
            "Substructure" => PreviewCell.Deck,
            "Bridge" => PreviewCell.Bridge,
            "GoldTile" => PreviewCell.Gold,
            "TileSlate" or "FlagstoneSlate" or "FineTileSlate" => PreviewCell.Slate,
            _ => PreviewCell.Floor,
        };

        internal static PreviewCell? Built(string thing) => thing switch
        {
            "Wall" or "GravshipHull" => PreviewCell.Wall,
            "Door" or "Autodoor" or "SecurityDoor" or "VacBarrier" => PreviewCell.Door,
            "Granite" or "Slate" or "Sandstone" or "Limestone" or "Marble" => PreviewCell.Rock,
            "Sandbags" or "Barricade" or "CE_Embrasure" or "AncientConcreteBarrier" => PreviewCell.Cover,
            "TrapSpike" => PreviewCell.Trap,
            "PowerConduit" => PreviewCell.Conduit,
            _ when thing.StartsWith("Turret_", StringComparison.Ordinal) || thing.EndsWith("Turret", StringComparison.Ordinal) => PreviewCell.Turret,
            _ when thing.StartsWith("Chunk", StringComparison.Ordinal) => PreviewCell.Cover,
            _ when thing.StartsWith("Plant_Tree", StringComparison.Ordinal) => PreviewCell.Tree,
            _ when thing.StartsWith("Plant_", StringComparison.Ordinal) => PreviewCell.Crop,
            _ => null,
        };
    }
}

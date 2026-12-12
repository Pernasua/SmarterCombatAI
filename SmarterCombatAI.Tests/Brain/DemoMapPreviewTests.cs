using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoMapPreviewTests
    {
        private const string Small = @"{
            ""format"": ""rwsim-map-1"", ""name"": ""small"", ""width"": 6, ""height"": 4, ""default_terrain"": ""Sand"",
            ""terrain"": [
                {""x"": 0, ""z"": 0, ""def"": ""WaterDeep""}, {""x"": 1, ""z"": 0, ""def"": ""WoodPlankFloor""},
                {""x"": 2, ""z"": 0, ""def"": ""Concrete""}, {""x"": 3, ""z"": 0, ""def"": ""SoilRich""}
            ],
            ""things"": [
                {""def"": ""PowerConduit"", ""x"": 2, ""z"": 0}, {""def"": ""Wall"", ""stuff"": ""BlocksGranite"", ""x"": 2, ""z"": 0},
                {""def"": ""PowerConduit"", ""x"": 1, ""z"": 0}, {""def"": ""HiddenConduit"", ""x"": 4, ""z"": 0},
                {""def"": ""Plant_Potato"", ""x"": 3, ""z"": 0}, {""def"": ""Plant_TreeOak"", ""x"": 5, ""z"": 0},
                {""def"": ""Door"", ""stuff"": ""WoodLog"", ""x"": 0, ""z"": 1}, {""def"": ""Granite"", ""x"": 1, ""z"": 1},
                {""def"": ""Turret_MiniTurret"", ""x"": 2, ""z"": 1}, {""def"": ""Sandbags"", ""x"": 3, ""z"": 1},
                {""def"": ""ChunkSlate"", ""x"": 4, ""z"": 1}, {""def"": ""TrapSpike"", ""x"": 5, ""z"": 1},
                {""def"": ""Bed"", ""x"": 0, ""z"": 2}
            ]
        }";

        [Fact]
        public void ACellTakesTheMostSolidThingOnIt()
        {
            DemoMapBlueprint blueprint = DemoMapBlueprint.Parse(Small, "small.json");
            PreviewCell[] cells = DemoMapPreview.Cells(blueprint);

            Assert.Equal(24, cells.Length);
            Assert.Equal(new[]
            {
                PreviewCell.DeepWater, PreviewCell.Conduit, PreviewCell.Wall, PreviewCell.Crop, PreviewCell.Sand, PreviewCell.Tree,
                PreviewCell.Door, PreviewCell.Rock, PreviewCell.Turret, PreviewCell.Cover, PreviewCell.Cover, PreviewCell.Trap,
            }, cells[..12]);

            // Furniture and bare ground leave the terrain showing.
            Assert.All(cells[12..], cell => Assert.Equal(PreviewCell.Sand, cell));
        }

        [Fact]
        public void RaidersLineUpTwoCellsInsideTheirEdgeAboutTheColonyCentre()
        {
            DemoMapBlueprint blueprint = DemoMapBlueprint.LoadEmbedded("harrow_ridge_colony");
            BlueprintCell center = blueprint.EffectiveCenter;

            for (int i = 0; i < 8; i++)
            {
                int along = i * 2 - 7;
                Assert.Equal((2, center.Z + along), Position(blueprint.AttackerStart("west", i, 8)));
                Assert.Equal((blueprint.Width - 3, center.Z + along), Position(blueprint.AttackerStart("east", i, 8)));
                Assert.Equal((center.X + along, 2), Position(blueprint.AttackerStart("south", i, 8)));
                Assert.Equal((center.X + along, blueprint.Height - 3), Position(blueprint.AttackerStart("north", i, 8)));
            }
        }

        [Fact]
        public void EveryEmbeddedMapDrawsAndKeepsARaidingPartyOnTheMap()
        {
            foreach (string name in DemoMapBlueprint.ListEmbeddedNames())
            {
                DemoMapBlueprint blueprint = DemoMapBlueprint.LoadEmbedded(name);
                PreviewCell[] cells = DemoMapPreview.Cells(blueprint);
                Assert.Equal(blueprint.Width * blueprint.Height, cells.Length);
                if (name == "ce_manned_battery")
                    Assert.Contains(PreviewCell.Turret, cells);
                else
                    Assert.Contains(PreviewCell.Wall, cells);

                if (name == "imported_prefab_base")
                {
                    Assert.Empty(blueprint.AttackerEdges);
                    Assert.Equal(-2, blueprint.AttackerStart("west", 0, 8).X);
                }
                else
                    Assert.NotEmpty(blueprint.AttackerEdges);
                foreach (string edge in blueprint.AttackerEdges)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        BlueprintCell start = blueprint.AttackerStart(edge, i, 8);
                        Assert.True(start.X >= 0 && start.X < blueprint.Width && start.Z >= 0 && start.Z < blueprint.Height,
                            name + ": a raider is aimed off the " + edge + " edge at " + start.X + "," + start.Z);
                    }
                }
            }
        }

        private static (int, int) Position(BlueprintCell cell) => (cell.X, cell.Z);
    }
}

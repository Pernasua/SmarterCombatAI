using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoMapLibraryTests
    {
        private const string Landing = """
            {
              "format":"rwsim-map-1","name":"Landing","width":30,"height":27,
              "default_terrain":"Space","in_vacuum":true,
              "foundations":[{"def":"Substructure","x":5,"z":0},{"def":"Substructure","x":6,"z":0}],
              "terrain":[{"def":"MetalTile","x":6,"z":0}],
              "things":[{"def":"GravshipHull","x":6,"z":1},{"def":"Door","x":4,"z":1,"hold_open":true,"rot":"east"}]
            }
            """;

        [Fact]
        public void MapLibraryIncludesBothSplitsAndLooseFilesDespiteRepeatedDisplayNames()
        {
            DirectoryInfo root = Directory.CreateTempSubdirectory();
            try
            {
                DirectoryInfo train = root.CreateSubdirectory("pack/train");
                DirectoryInfo eval = root.CreateSubdirectory("pack/eval");
                File.WriteAllText(Path.Combine(train.FullName, "tier_0.json"), Landing);
                File.WriteAllText(Path.Combine(eval.FullName, "tier_3.json"), Landing);
                File.WriteAllText(Path.Combine(root.FullName, "solo.json"), Landing.Replace("Landing", "Solo"));
                File.WriteAllText(Path.Combine(root.FullName, "MANIFEST.json"), "{}");
                File.WriteAllText(Path.Combine(root.FullName, "broken.json"), "{");
                File.WriteAllText(Path.Combine(root.FullName, "harrow_ridge_colony.json"), Landing);

                var issues = new List<string>();
                var maps = DemoMapLibrary.Read(root.FullName, issues.Add);
                Assert.Contains("broken.json", Assert.Single(issues));
                Assert.Equal(new[] { "solo", "tier_0", "tier_3" }, maps.Select(x => x.Key).Order());
                Assert.Equal(maps.Count, maps.Select(x => x.Title).Distinct().Count());
                Assert.All(maps, x => Assert.True(x.Blueprint.InVacuum));
                Assert.Empty(DemoMapLibrary.Read(Path.Combine(root.FullName, "missing"), issues.Add));
            }
            finally
            {
                root.Delete(true);
            }
        }

        [Fact]
        public void PreviewDistinguishesEmptySpaceBareDeckAndFinishedFloor()
        {
            var map = DemoMapBlueprint.Parse(Landing, "landing.json");
            Assert.True(map.InVacuum);
            var cells = DemoMapPreview.Cells(map);
            Assert.Equal(PreviewCell.Space, cells[0]);
            Assert.Equal(PreviewCell.Deck, cells[5]);
            Assert.Equal(PreviewCell.LightFloor, cells[6]);
            Assert.Equal(PreviewCell.Wall, cells[map.Width + 6]);
            Assert.True(map.Things[1].Open);
            Assert.Equal(1, map.Things[1].Rot);
        }

        [Fact]
        public void BridgeRendersAboveItsChannelAndTheUnderlyingWaterIsPreserved()
        {
            var map = DemoMapBlueprint.LoadEmbedded("lantern_quay");
            var cells = DemoMapPreview.Cells(map);
            Assert.Equal(96, map.Foundations.Count);
            var terrain = map.Terrain.ToDictionary(t => (t.X, t.Z), t => t.DefName);
            foreach (var bridge in map.Foundations)
            {
                Assert.Equal("Bridge", bridge.DefName);
                Assert.True(terrain[(bridge.X, bridge.Z)] is "WaterDeep" or "WaterShallow");
                Assert.Equal(PreviewCell.Bridge, cells[bridge.Z * map.Width + bridge.X]);
            }
        }

        [Fact]
        public void ArmoryKeepsStandContentsAndFiltersIncludingMaterials()
        {
            var map = DemoMapBlueprint.LoadEmbedded("armory_keep_ce_250");
            var stands = map.Things.Where(t => t.DefName == "Building_OutfitStand").ToArray();
            Assert.Equal(3, stands.Length);
            Assert.All(stands, s => Assert.Equal(3, s.Contents.Count));
            Assert.Contains("Weapons", stands[0].StorageAllow);
            Assert.Contains("ApparelUtility", stands[2].StorageAllow);
            Assert.Contains(stands[2].Contents, t => t.DefName == "MeleeWeapon_Mace" && t.Stuff == "Steel");
        }

        [Theory]
        [InlineData("\"width\":30", "\"width\":80000")]
        [InlineData("\"x\":5", "\"x\":30")]
        [InlineData("\"x\":6", "\"x\":-1")]
        [InlineData("\"z\":1", "\"z\":27")]
        public void InvalidGeometryCannotReachPreviewOrMapGeneration(string from, string to)
        {
            Assert.Throws<ModelFormatException>(() => DemoMapBlueprint.Parse(Landing.Replace(from, to), "bad.json"));
        }
    }
}

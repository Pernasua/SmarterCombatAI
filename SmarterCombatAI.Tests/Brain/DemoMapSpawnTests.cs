using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoMapSpawnTests
    {
        private static bool CanStand(string terrain) => terrain is not ("WaterDeep" or "WaterShallow" or "Space");

        [Fact]
        public void BoardingNeedsDistinctFreeDeckCellsForBothTeams()
        {
            var map = DemoMapBlueprint.Parse("""
                {
                  "format":"rwsim-map-1","name":"Landing","width":30,"height":27,
                  "default_terrain":"Space","in_vacuum":true,
                  "foundations":[{"def":"Substructure","x":5,"z":0},{"def":"Substructure","x":6,"z":0},
                                 {"def":"Substructure","x":6,"z":0}],
                  "terrain":[{"def":"MetalTile","x":7,"z":0}]
                }
                """, "landing.json");

            Assert.False(map.CanFieldTeams(8, 6, [], CanStand));
            Assert.True(map.CanFieldTeams(1, 1, [], CanStand));
            Assert.False(map.CanFieldTeams(1, 1, [new BlueprintCell(5, 0)], CanStand));
        }

        [Fact]
        public void GroundRaidCanUseBridgesAndEnterFromOutsideThePlan()
        {
            var map = DemoMapBlueprint.Parse("""
                {
                  "format":"rwsim-map-1","name":"Quay","width":3,"height":3,
                  "default_terrain":"WaterDeep",
                  "foundations":[{"def":"Bridge","x":1,"z":1}]
                }
                """, "quay.json");

            Assert.True(map.CanFieldTeams(8, 1, [], CanStand));
            Assert.False(map.CanFieldTeams(8, 2, [], CanStand));
        }

        [Fact]
        public void AllBundledRaidsHaveSpaceForTheirTeams()
        {
            foreach (string name in DemoMapBlueprint.ListEmbeddedNames())
            {
                var map = DemoMapBlueprint.LoadEmbedded(name);
                Assert.True(map.CanFieldTeams(8, 6, [], CanStand), name);
            }
        }
    }
}

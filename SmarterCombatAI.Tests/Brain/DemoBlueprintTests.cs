using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoBlueprintTests
    {
        private static readonly string[] ExpectedBlueprints =
        {
            "amberfield_freehold",
            "armory_keep_250",
            "armory_keep_ce_250",
            "bastion_mortars_240",
            "blackreach_depot",
            "ce_manned_battery",
            "ce_raid_power_grid_killbox",
            "ce_raid_power_grid_killbox_hidden",
            "cinderpeak_works",
            "citadel_armory_250",
            "citadel_armory_ce_250",
            "citadel_corner_250",
            "firebase_kestrel",
            "granite_keep_220",
            "greywatch_prison",
            "halcyon_ring",
            "harrow_ridge_colony",
            "heronmere_citadel",
            "imported_prefab_base",
            "ironvein_hold",
            "kepler_drydock",
            "kingsrest_abbey",
            "lantern_quay",
            "meridian_port",
            "mortar_battery_outpost",
            "ninefold_lattice",
            "orbital_breach",
            "outpost_bunker_200",
            "raid_power_grid_killbox",
            "raid_power_grid_killbox_hidden",
            "redoubt_killbox_220",
            "saltmarsh_crossing",
            "sample_base",
            "siege_battery_220",
            "siege_camp_240",
            "stonefall_quarry",
            "sunspire_caravanserai",
            "sunwheel_gardens",
            "tessaly_drift",
            "vesper_hangar",
            "watchtower_fortress_250",
            "waystation_1107",
            "waystation_2311",
        };

        private static readonly string[] Bases =
        {
            "amberfield_freehold",
            "blackreach_depot",
            "cinderpeak_works",
            "firebase_kestrel",
            "greywatch_prison",
            "harrow_ridge_colony",
            "heronmere_citadel",
            "ironvein_hold",
            "kingsrest_abbey",
            "saltmarsh_crossing",
            "stonefall_quarry",
            "sunspire_caravanserai",
        };

        private static readonly string[] MortarBases =
        {
            "blackreach_depot",
            "cinderpeak_works",
            "firebase_kestrel",
            "harrow_ridge_colony",
            "heronmere_citadel",
            "ironvein_hold",
        };

        [Fact]
        public void EmbeddedBlueprintsIncludeEveryCollectionAndIndependentScenario()
        {
            IReadOnlyList<string> embedded = DemoMapBlueprint.ListEmbeddedNames();

            Assert.Equal(ExpectedBlueprints, embedded);
            foreach (string name in ExpectedBlueprints)
                Assert.True(DemoMapBlueprint.HasEmbedded(name), "Missing embedded blueprint: " + name);
            Assert.False(DemoMapBlueprint.HasEmbedded("does_not_exist"));
            Assert.False(DemoMapBlueprint.HasEmbedded(null));
            Assert.Throws<FileNotFoundException>(() => DemoMapBlueprint.LoadEmbedded("does_not_exist"));
        }

        [Fact]
        public void EveryEmbeddedBlueprintParsesWithinDemoMapBounds()
        {
            var validEdges = new HashSet<string>(StringComparer.Ordinal) { "north", "south", "east", "west" };

            foreach (string name in DemoMapBlueprint.ListEmbeddedNames())
            {
                DemoMapBlueprint bp = DemoMapBlueprint.LoadEmbedded(name);

                Assert.False(string.IsNullOrWhiteSpace(bp.Name));
                Assert.InRange(bp.Width, 10, 250);
                Assert.InRange(bp.Height, 10, 250);
                Assert.True(bp.ArenaSize >= Math.Max(bp.Width, bp.Height) + 2 * DemoMapBlueprint.ArenaMargin);
                Assert.False(string.IsNullOrWhiteSpace(bp.DefaultTerrain));
                Assert.NotEmpty(bp.Things);

                Assert.InRange(bp.EffectiveCenter.X, 0, bp.Width - 1);
                Assert.InRange(bp.EffectiveCenter.Z, 0, bp.Height - 1);

                foreach (BlueprintCellDef tile in bp.Terrain)
                {
                    Assert.InRange(tile.X, 0, bp.Width - 1);
                    Assert.InRange(tile.Z, 0, bp.Height - 1);
                    Assert.False(string.IsNullOrWhiteSpace(tile.DefName));
                }

                foreach (BlueprintCellDef roof in bp.Roofs)
                {
                    Assert.InRange(roof.X, 0, bp.Width - 1);
                    Assert.InRange(roof.Z, 0, bp.Height - 1);
                    Assert.False(string.IsNullOrWhiteSpace(roof.DefName));
                }

                foreach (BlueprintThing thing in bp.Things)
                {
                    Assert.InRange(thing.X, 0, bp.Width - 1);
                    Assert.InRange(thing.Z, 0, bp.Height - 1);
                    Assert.InRange(thing.Rot, 0, 3);
                    Assert.False(string.IsNullOrWhiteSpace(thing.DefName));
                }

                foreach (BlueprintCell cell in bp.DefenderCells)
                {
                    Assert.InRange(cell.X, 0, bp.Width - 1);
                    Assert.InRange(cell.Z, 0, bp.Height - 1);
                }

                foreach (string edge in bp.AttackerEdges)
                    Assert.Contains(edge, validEdges);
            }
        }

        [Fact]
        public void PowerGridBlueprintsMatchExposedAndHiddenConduitContracts()
        {
            DemoMapBlueprint exposed = DemoMapBlueprint.LoadEmbedded("raid_power_grid_killbox");
            DemoMapBlueprint hidden = DemoMapBlueprint.LoadEmbedded("raid_power_grid_killbox_hidden");

            Assert.Equal(45, exposed.Width);
            Assert.Equal(33, exposed.Height);
            Assert.Equal(16, exposed.Things.Count(t => t.DefName == "PowerConduit"));
            Assert.Equal(0, exposed.Things.Count(t => t.DefName == "HiddenConduit"));
            Assert.Equal(1, exposed.Things.Count(t => t.DefName == "WoodFiredGenerator"));
            Assert.Equal(1, exposed.Things.Count(t => t.DefName == "Battery"));
            Assert.Equal(2, exposed.Things.Count(t => t.DefName == "Turret_MiniTurret"));
            Assert.Equal(12, exposed.DefenderCells.Count);
            Assert.Equal(new[] { "west", "south" }, exposed.AttackerEdges);

            Assert.Equal(45, hidden.Width);
            Assert.Equal(33, hidden.Height);
            Assert.Equal(0, hidden.Things.Count(t => t.DefName == "PowerConduit"));
            Assert.Equal(16, hidden.Things.Count(t => t.DefName == "HiddenConduit"));
            Assert.Equal(1, hidden.Things.Count(t => t.DefName == "WoodFiredGenerator"));
            Assert.Equal(1, hidden.Things.Count(t => t.DefName == "Battery"));
            Assert.Equal(2, hidden.Things.Count(t => t.DefName == "Turret_MiniTurret"));
            Assert.Equal(12, hidden.DefenderCells.Count);
            Assert.Equal(new[] { "west", "south" }, hidden.AttackerEdges);
        }

        [Fact]
        public void BasesAreLargeMapsWithAPicketBeyondTheGarrison()
        {
            foreach (string name in Bases)
            {
                DemoMapBlueprint bp = DemoMapBlueprint.LoadEmbedded(name);

                Assert.InRange(bp.Width, 110, 120);
                Assert.Equal(100, bp.Height);
                Assert.Equal(2, bp.AttackerEdges.Count);
                Assert.Equal(14, bp.DefenderCells.Count);
                Assert.Contains(bp.Things, t => t.DefName == "Turret_MiniTurret");
                Assert.Contains(bp.Things, t => t.DefName == "PowerConduit");
                Assert.Contains(bp.Things, t => t.DefName.StartsWith("Medicine", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void BasesAreLitAndKeepAStockedArmory()
        {
            foreach (string name in Bases)
            {
                DemoMapBlueprint bp = DemoMapBlueprint.LoadEmbedded(name);

                Assert.True(bp.Things.Count(t => t.DefName == "StandingLamp") >= 20, name + " is short of lamps");
                Assert.True(bp.Things.Count(t => t.DefName.StartsWith("Gun_", StringComparison.Ordinal)) >= 6, name + " is short of guns");
                Assert.True(bp.Things.Count(t => t.DefName == "Apparel_ArmorRecon") >= 3, name + " is short of armor");
                Assert.True(bp.Things.Count(t => t.DefName == "Apparel_SimpleHelmet") >= 3, name + " is short of helmets");
                Assert.Contains(bp.Things, t => t.DefName == "Shelf" || t.DefName == "ShelfSmall");

                // Rules the shared maps keep for the simulator's map validator: no flak vest, and every hospital bed is steel.
                Assert.DoesNotContain(bp.Things, t => t.DefName == "Apparel_FlakVest");
                Assert.All(bp.Things.Where(t => t.DefName == "HospitalBed"), bed => Assert.Equal("Steel", bed.Stuff));
            }
        }

        [Fact]
        public void HalfTheBasesFieldSteelMortarsWithShellsToFire()
        {
            foreach (string name in Bases)
            {
                DemoMapBlueprint bp = DemoMapBlueprint.LoadEmbedded(name);
                List<BlueprintThing> mortars = bp.Things.Where(t => t.DefName == "Turret_Mortar").ToList();

                if (!MortarBases.Contains(name))
                {
                    Assert.Empty(mortars);
                    continue;
                }

                Assert.InRange(mortars.Count, 1, 3);
                Assert.All(mortars, mortar => Assert.Equal("Steel", mortar.Stuff));
                Assert.All(mortars, mortar => Assert.Equal(1f, mortar.FuelRatio));
                Assert.True(bp.Things.Count(t => t.DefName == "Shell_HighExplosive") >= 3 * mortars.Count, name + " is short of shells");
            }
        }

        [Fact]
        public void TheArenaGrowsOnlyForABlueprintThatNeedsIt()
        {
            Assert.Equal(75, DemoMapBlueprint.LoadEmbedded("raid_power_grid_killbox").ArenaSize);
            Assert.Equal(128, DemoMapBlueprint.LoadEmbedded("harrow_ridge_colony").ArenaSize);
            Assert.Equal(128, DemoMapBlueprint.LoadEmbedded("amberfield_freehold").ArenaSize);
            Assert.Equal(124, DemoMapBlueprint.LoadEmbedded("cinderpeak_works").ArenaSize);
            Assert.Equal(258, DemoMapBlueprint.LoadEmbedded("watchtower_fortress_250").ArenaSize);
        }

        [Fact]
        public void DemoScenarioHasAStartingPartWithoutExpansions()
        {
            var defs = XDocument.Load(FindRepoFile(Path.Combine("Defs", "DemoDefs", "SCA_Demos.xml")));
            var scenario = defs.Root!.Elements("ScenarioDef").Single(d => (string)d.Element("defName") == "SCA_DemoScenario");

            // ScenarioBase supplies only the Odyssey orbit layer. Core rejects an empty parts list.
            var parts = scenario.Elements("scenario").Elements("parts").Elements("li");
            Assert.Contains(parts, part => part.Element("def") != null &&
                !part.AncestorsAndSelf().Any(e => e.Attribute("MayRequire") != null));
        }

        [Fact]
        public void DemoDefsXmlCoversEveryEmbeddedBlueprintWithUniqueNames()
        {
            string xmlPath = FindRepoFile(Path.Combine("Defs", "DemoDefs", "SCA_Demos.xml"));
            XDocument doc = XDocument.Load(xmlPath);
            List<XElement> scenes = doc.Root!.Elements("SmarterCombatAI.Demos.DemoScene").ToList();

            Assert.Equal(ExpectedBlueprints.Length + 13, scenes.Count);

            var defNames = new HashSet<string>(StringComparer.Ordinal);
            var labels = new HashSet<string>(StringComparer.Ordinal);
            var referencedBlueprints = new HashSet<string>(StringComparer.Ordinal);
            var referencedPrefabs = new HashSet<string>(StringComparer.Ordinal);
            int coreCount = 0;
            int manhunterCount = 0;
            int powerCount = 0;
            var categories = new Dictionary<string, int>();
            int odysseyCount = 0;

            foreach (XElement scene in scenes)
            {
                string defName = scene.Element("defName")?.Value;
                string label = scene.Element("label")?.Value;
                string arena = scene.Element("arena")?.Value;
                string category = scene.Element("category")?.Value;
                string blueprint = scene.Element("blueprint")?.Value;
                string prefab = scene.Element("prefab")?.Value;
                string requiresOdyssey = scene.Element("requiresOdyssey")?.Value;
                string teams = scene.Element("teams")?.Value;
                string description = scene.Element("description")?.Value;

                Assert.False(string.IsNullOrWhiteSpace(defName));
                Assert.False(string.IsNullOrWhiteSpace(label));
                Assert.False(string.IsNullOrWhiteSpace(teams));
                Assert.False(string.IsNullOrWhiteSpace(description));
                Assert.True(defNames.Add(defName!), "Duplicate demo defName: " + defName);
                Assert.True(labels.Add(label!), "Duplicate demo label: " + label);

                if (blueprint != null)
                {
                    bool ceOnly = blueprint.StartsWith("ce_", StringComparison.Ordinal)
                        || blueprint.Contains("_ce_", StringComparison.Ordinal);
                    Assert.Equal(ceOnly, (bool?)scene.Element("requiresCE") ?? false);
                }
                switch (category)
                {
                    case "Core":
                        coreCount++;
                        Assert.Null(blueprint);
                        Assert.Null(prefab);
                        break;
                    case "Manhunter":
                        manhunterCount++;
                        Assert.Equal("Manhunter", arena);
                        Assert.Null(prefab);
                        if (!string.IsNullOrWhiteSpace(blueprint))
                            Assert.True(DemoMapBlueprint.HasEmbedded(blueprint), "Missing Manhunter blueprint: " + blueprint);
                        break;
                    case "PowerGrid":
                        powerCount++;
                        Assert.Equal("PowerGrid", arena);
                        Assert.Null(prefab);
                        Assert.True(DemoMapBlueprint.HasEmbedded(blueprint), "Missing PowerGrid blueprint: " + blueprint);
                        Assert.True(referencedBlueprints.Add(blueprint!), "Duplicate blueprint scene: " + blueprint);
                        break;
                    case "Blueprint":
                    case "Fortress":
                    case "Armory":
                    case "Orbital":
                    case "Outpost":
                        categories[category] = categories.GetValueOrDefault(category) + 1;
                        if (category is "Orbital" or "Armory" || blueprint == "siege_camp_240")
                            Assert.Equal("true", requiresOdyssey);
                        Assert.Equal("Blueprint", arena);
                        Assert.Null(prefab);
                        Assert.True(DemoMapBlueprint.HasEmbedded(blueprint), "Missing Blueprint scene map: " + blueprint);
                        Assert.True(referencedBlueprints.Add(blueprint!), "Duplicate blueprint scene: " + blueprint);
                        break;
                    case "Odyssey":
                        odysseyCount++;
                        Assert.Equal("Prefab", arena);
                        Assert.Null(blueprint);
                        Assert.Equal("true", requiresOdyssey);
                        Assert.False(string.IsNullOrWhiteSpace(prefab));
                        Assert.True(referencedPrefabs.Add(prefab!), "Duplicate Odyssey prefab scene: " + prefab);
                        break;
                    default:
                        Assert.Fail("Unexpected DemoCategory: " + category);
                        break;
                }
            }

            Assert.Equal(7, coreCount);
            Assert.Equal(3, manhunterCount);
            Assert.Equal(4, powerCount);
            Assert.Equal(14, categories["Blueprint"]);
            Assert.Equal(8, categories["Fortress"]);
            Assert.Equal(4, categories["Armory"]);
            Assert.Equal(9, categories["Orbital"]);
            Assert.Equal(4, categories["Outpost"]);
            Assert.Equal(3, odysseyCount);
            Assert.Equal(DemoMapBlueprint.ListEmbeddedNames(), referencedBlueprints.OrderBy(x => x, StringComparer.Ordinal).ToList());
        }

        [Fact]
        public void RefusesUnexpectedBlueprintFormat()
        {
            const string badJson = "{\"format\":\"rwsim-map-9\",\"name\":\"bad\",\"width\":10,\"height\":10}";
            Assert.Throws<ModelFormatException>(() => DemoMapBlueprint.Parse(badJson, "bad.json"));
        }

        private static string FindRepoFile(string relativePath)
        {
            DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, relativePath);
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException("Could not locate repository file: " + relativePath);
        }
    }
}

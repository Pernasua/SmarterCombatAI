using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using SmarterCombatAI.Brain;
using Verse;

namespace SmarterCombatAI.Demos
{
    /// <summary>Builds fixed demo arenas and embedded rwsim-map-1 colony blueprints on a fresh map.</summary>
    internal sealed class DemoTerrain
    {
        private readonly Map map;
        private readonly Faction owner;
        private readonly DemoPreviewLayout preview;
        private readonly IntVec3 center;

        private DemoTerrain(Map map, Faction owner, DemoPreviewLayout preview = null)
        {
            this.map = map;
            this.owner = owner;
            this.preview = preview;
            center = map?.Center ?? preview.Bounds.CenterCell;
        }

        internal static DemoMapBlueprint Build(Map map, DemoScene scene, Faction defender, out IntVec3 origin)
        {
            if (scene.UsesBlueprint)
            {
                DemoMapBlueprint blueprint = DemoMapBlueprint.LoadEmbedded(scene.blueprint);
                origin = BuildBlueprint(map, blueprint, defender);
                return blueprint;
            }

            origin = IntVec3.Zero;
            new DemoTerrain(map, scene.IsRaid ? defender : null).BuildArena(scene.arena);
            return null;
        }

        internal static DemoPreviewLayout PreviewArena(DemoArena arena)
        {
            int size = DemoMapBlueprint.MinArenaSize;
            var layout = new DemoPreviewLayout(new CellRect(0, 0, size, size));
            new DemoTerrain(null, null, layout).BuildArena(arena);
            return layout;
        }

        private void BuildArena(DemoArena arena)
        {
            switch (arena)
            {
                case DemoArena.Duel:
                    Duel();
                    break;
                case DemoArena.Crossfire:
                    Crossfire();
                    break;
                case DemoArena.Crucible:
                case DemoArena.Mechanitors:
                    Crucible();
                    break;
                case DemoArena.Compound:
                case DemoArena.MechAssault:
                case DemoArena.Manhunter:
                    Compound();
                    break;
                case DemoArena.Interior:
                    Interior();
                    break;
            }
            if (map != null)
                EnergizeConnectedPowerNets(map);
        }

        internal static CellRect BuildPrefab(Map map, DemoScene scene, Faction defender)
        {
            PrefabDef prefabDef = DefDatabase<PrefabDef>.GetNamed(scene.prefab);
            var spawned = new List<Thing>();
            PrefabUtility.SpawnPrefab(prefabDef, map, map.Center, Rot4.North, defender, spawned);

            var fuelField = AccessTools.Field(typeof(CompRefuelable), "fuel");
            foreach (Thing thing in spawned)
            {
                if (thing == null || thing.Destroyed)
                    continue;
                thing.TryGetComp<CompCanBeDormant>()?.WakeUp();
                if (thing.TryGetComp<CompRefuelable>() is { } refuel && fuelField != null)
                    fuelField.SetValue(refuel, refuel.Props.fuelCapacity);
                if (thing.TryGetComp<CompPowerBattery>() is { } battery)
                    battery.SetStoredEnergyPct(1f);
            }

            EnergizeConnectedPowerNets(map);
            foreach (Thing thing in spawned)
            {
                if (thing != null && !thing.Destroyed)
                    thing.TryGetComp<CompGlower>()?.UpdateLit(map);
            }

            var stock = new List<(Thing Item, IntVec3 Cell)>();
            foreach (Thing thing in spawned)
            {
                if (thing?.Spawned == true && DemoStock.IsStock(thing.def))
                    stock.Add((thing, thing.Position));
            }
            DemoStock.Place(map, defender, stock);
            map.avoidGrid.Regenerate();
            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            return GenAdj.OccupiedRect(map.Center, Rot4.North, prefabDef.size);
        }

        private static IntVec3 BuildBlueprint(Map map, DemoMapBlueprint blueprint, Faction defender)
        {
            int originX = Math.Max(DemoMapBlueprint.ArenaMargin, (map.Size.x - blueprint.Width) / 2);
            int originZ = Math.Max(DemoMapBlueprint.ArenaMargin, (map.Size.z - blueprint.Height) / 2);
            var origin = new IntVec3(originX, 0, originZ);

            TerrainDef defaultTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail(blueprint.DefaultTerrain)
                ?? TerrainDefOf.Soil;
            for (int z = 0; z < blueprint.Height; z++)
            {
                for (int x = 0; x < blueprint.Width; x++)
                {
                    var cell = new IntVec3(originX + x, 0, originZ + z);
                    if (cell.InBounds(map))
                    {
                        map.terrainGrid.SetTerrain(cell, defaultTerrain);
                        map.roofGrid.SetRoof(cell, null);
                    }
                }
            }

            foreach (BlueprintCellDef tile in blueprint.Terrain)
            {
                TerrainDef td = DefDatabase<TerrainDef>.GetNamedSilentFail(tile.DefName);
                var cell = new IntVec3(originX + tile.X, 0, originZ + tile.Z);
                if (td != null && cell.InBounds(map))
                    map.terrainGrid.SetTerrain(cell, td);
            }

            foreach (BlueprintCellDef roof in blueprint.Roofs)
            {
                RoofDef rd = DefDatabase<RoofDef>.GetNamedSilentFail(roof.DefName);
                var cell = new IntVec3(originX + roof.X, 0, originZ + roof.Z);
                if (rd != null && cell.InBounds(map))
                    map.roofGrid.SetRoof(cell, rd);
            }

            var spawnedBuildings = new List<(Building Building, BlueprintThing Spec)>();
            var stock = new List<(Thing Item, IntVec3 Cell)>();
            SpawnBlueprintPass(map, blueprint, origin, defender, conduitsOnly: true, spawnedBuildings, stock);
            SpawnBlueprintPass(map, blueprint, origin, defender, conduitsOnly: false, spawnedBuildings, stock);

            var defenderStarts = new HashSet<IntVec3>();
            foreach (BlueprintCell cell in blueprint.DefenderCells)
                defenderStarts.Add(new IntVec3(origin.x + cell.X, 0, origin.z + cell.Z));
            DemoStock.Place(map, defender, stock, defenderStarts);

            var fuelField = AccessTools.Field(typeof(CompRefuelable), "fuel");
            HashSet<Building> explicitOff = null;
            foreach (var (building, spec) in spawnedBuildings)
            {
                if (building.TryGetComp<CompRefuelable>() is { } refuel)
                {
                    float ratio = spec.FuelRatio ?? (building.TryGetComp<CompPowerPlant>() != null ? 1f : -1f);
                    if (ratio >= 0f && fuelField != null)
                        fuelField.SetValue(refuel, Math.Clamp(ratio, 0f, 1f) * refuel.Props.fuelCapacity);
                }
                if (building.TryGetComp<CompPowerBattery>() is { } battery)
                    battery.SetStoredEnergyPct(1f);
                if (spec.PowerOn == false)
                {
                    explicitOff ??= new HashSet<Building>();
                    explicitOff.Add(building);
                }
            }

            EnergizeConnectedPowerNets(map, explicitOff);
            foreach (var (building, _) in spawnedBuildings)
            {
                if (building != null && !building.Destroyed)
                    building.TryGetComp<CompGlower>()?.UpdateLit(map);
            }

            map.avoidGrid.Regenerate();
            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            return origin;
        }

        /// <summary>
        /// Rebuilds power nets and immediately powers on validly connected items on nets that can
        /// sustain them (skipping buildings in <paramref name="explicitOff"/>).
        /// </summary>
        internal static void EnergizeConnectedPowerNets(Map map, HashSet<Building> explicitOff = null)
        {
            if (map == null)
                return;

            map.powerNetManager.UpdatePowerNetsAndConnections_First();
            bool electricityDisabled = map.gameConditionManager.ElectricityDisabled(map);

            if (explicitOff != null)
            {
                foreach (Building building in explicitOff)
                {
                    if (building != null && !building.Destroyed && building.TryGetComp<CompPowerTrader>() is { } offTrader)
                        offTrader.PowerOn = false;
                }
            }

            List<PowerNet> nets = map.powerNetManager.AllNetsListForReading;
            for (int n = 0; n < nets.Count; n++)
            {
                PowerNet net = nets[n];
                List<CompPowerTrader> comps = net.powerComps;

                // Pass 1: bring connected producers online and refresh their output before consumers.
                for (int i = 0; i < comps.Count; i++)
                {
                    CompPowerTrader trader = comps[i];
                    CompPowerPlant plant = trader as CompPowerPlant;
                    if (plant == null && trader.Props.PowerConsumption >= 0f)
                        continue;
                    ThingWithComps parent = trader.parent;
                    if (parent == null || !parent.Spawned || parent.Destroyed)
                        continue;
                    if (explicitOff != null && parent is Building b && explicitOff.Contains(b))
                    {
                        trader.PowerOn = false;
                    }
                    else if (FlickUtility.WantsToBeOn(parent) && !parent.IsBrokenDown() && !StunnedByEmp(parent))
                    {
                        trader.PowerOn = true;
                    }

                    plant?.UpdateDesiredPowerOutput();
                }

                if (electricityDisabled)
                    continue;

                float gain = net.CurrentEnergyGainRate();
                float stored = net.CurrentStoredEnergy();
                float reserve = net.batteryComps.Count > 0 && stored >= 0.1f ? 5f : 0f;
                if (stored + gain < -1e-7f || stored - reserve + gain < 0f)
                    continue;

                // Pass 2: bring validly connected consumers online while the net can supply them.
                for (int i = 0; i < comps.Count; i++)
                {
                    CompPowerTrader trader = comps[i];
                    if (trader is CompPowerPlant || trader.Props.PowerConsumption < 0f || trader.PowerOn)
                        continue;
                    ThingWithComps parent = trader.parent;
                    if (parent == null || !parent.Spawned || parent.Destroyed)
                        continue;
                    if (explicitOff != null && parent is Building b && explicitOff.Contains(b))
                        continue;
                    if (!FlickUtility.WantsToBeOn(parent) || parent.IsBrokenDown() || StunnedByEmp(parent))
                        continue;

                    float drawPerTick = Math.Max(
                        -trader.EnergyOutputPerTick,
                        Math.Max(0f, trader.Props.PowerConsumption) * CompPower.WattsToWattDaysPerTick);
                    if (gain + stored >= drawPerTick - 1e-7f && stored - reserve + gain >= 0f)
                    {
                        trader.PowerOn = true;
                        gain -= drawPerTick;
                        parent.TryGetComp<CompGlower>()?.UpdateLit(map);
                    }
                }
            }
        }

        private static bool StunnedByEmp(ThingWithComps parent)
        {
            CompStunnable stunnable = parent.GetComp<CompStunnable>();
            return stunnable != null && stunnable.StunHandler.Stunned && stunnable.StunHandler.StunFromEMP;
        }

        private static void SpawnBlueprintPass(Map map, DemoMapBlueprint blueprint, IntVec3 origin,
            Faction defender, bool conduitsOnly, List<(Building Building, BlueprintThing Spec)> spawnedBuildings,
            List<(Thing Item, IntVec3 Cell)> stock)
        {
            var holdOpenField = AccessTools.Field(typeof(Building_Door), "holdOpenInt");
            foreach (BlueprintThing spec in blueprint.Things)
            {
                bool isConduit = spec.DefName == "PowerConduit" || spec.DefName == "HiddenConduit";
                if (isConduit != conduitsOnly)
                    continue;

                ThingDef def = ResolveThingDef(spec.DefName);
                if (def == null)
                    continue;

                var cell = new IntVec3(origin.x + spec.X, 0, origin.z + spec.Z);
                if (!cell.InBounds(map))
                    continue;

                ThingDef stuff = null;
                if (!string.IsNullOrEmpty(spec.Stuff))
                    stuff = DefDatabase<ThingDef>.GetNamedSilentFail(spec.Stuff);
                if (def.MadeFromStuff && stuff == null)
                    stuff = GenStuff.DefaultStuffFor(def);
                else if (!def.MadeFromStuff)
                    stuff = null;

                Thing thing = ThingMaker.MakeThing(def, stuff);
                if (string.Equals(spec.Faction, "defender", StringComparison.Ordinal) && defender != null && def.CanHaveFaction)
                    thing.SetFactionDirect(defender);

                if (spec.HpRatio.HasValue && def.useHitPoints)
                {
                    int hp = (int)Math.Round(thing.MaxHitPoints * Math.Clamp(spec.HpRatio.Value, 0.05f, 1f));
                    thing.HitPoints = Math.Clamp(hp, 1, thing.MaxHitPoints);
                }

                if (thing is Plant plant)
                    plant.Growth = 1f;

                if (DemoStock.IsStock(def))
                {
                    stock.Add((thing, cell));
                    continue;
                }

                var rot = new Rot4(spec.Rot & 3);
                GenSpawn.Spawn(thing, cell, map, rot, WipeMode.Vanish);

                if (thing is Building building)
                {
                    if (building is Building_Door door && spec.Open && holdOpenField != null)
                        holdOpenField.SetValue(door, true);
                    spawnedBuildings.Add((building, spec));
                }
            }
        }

        private static ThingDef ResolveThingDef(string defName)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def != null)
                return def;

            return defName switch
            {
                "AncientConcreteBarrier" => DefDatabase<ThingDef>.GetNamedSilentFail("Barricade"),
                "Gloomlight" => DefDatabase<ThingDef>.GetNamedSilentFail("StandingLamp"),
                _ => null,
            };
        }

        private void Duel()
        {
            Fill(-15, -7, 15, 7, TerrainDefOf.FlagstoneSandstone);
            for (int z = -2; z <= 2; z++)
            {
                Sandbag(-9, z);
                Sandbag(9, z);
            }
        }

        private void Crossfire()
        {
            Fill(-16, -12, 16, 12, TerrainDefOf.FlagstoneSandstone);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int z = -1; z <= 2; z++)
                    Wall(side * 5, z * side + 3 * side);
                for (int i = -1; i <= 1; i++)
                {
                    Sandbag(side * 9, i - 5);
                    Sandbag(side * 9, i + 5);
                }
                Barricade(side * 2, -6 * side);
                Barricade(side * 2, 0);
            }
        }

        private void Crucible()
        {
            Fill(-18, -14, 18, 14, TerrainDefOf.FlagstoneSandstone);
            for (int x = -10; x <= 10; x += 5)
            {
                for (int z = -9; z <= 9; z += 6)
                {
                    if (x == 0 && z == 0)
                        continue;
                    Wall(x, z);
                    Sandbag(x, z + (x < 0 ? 1 : -1));
                }
            }
        }

        private void Compound()
        {
            Fill(-27, -17, 24, 17, TerrainDefOf.FlagstoneSandstone);
            Fill(-26, -3, 23, 3, TerrainDefOf.Concrete);
            for (int z = -12; z <= 12; z++)
            {
                if (z == -6 || z == 0 || z == 6)
                    Door(-6, z);
                else
                    Wall(-6, z);

                if (z % 5 != 0 && z != -6 && z != 6)
                    Sandbag(1, z);
            }
            for (int x = -5; x <= 19; x++)
            {
                if (x == 6)
                {
                    Door(x, -12);
                    Door(x, 12);
                }
                else
                {
                    Wall(x, -12);
                    Wall(x, 12);
                }
            }
            for (int z = -11; z <= 11; z++)
            {
                if (z == 0)
                    Door(19, z);
                else
                    Wall(19, z);
            }

            for (int flank = -1; flank <= 1; flank += 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    Wall(-16 + i, 10 * flank);
                    Barricade(-14, (i + 2) * flank);
                    Sandbag(-3, (i + 12) * flank);
                }
                Spawn("Turret_MiniTurret", 2, 8 * flank);
            }
            for (int z = -8; z <= 8; z++)
                Spawn("PowerConduit", 3, z);
            Thing battery = Spawn("Battery", 4, -1);
            if (map != null)
                battery.TryGetComp<CompPowerBattery>().SetStoredEnergyPct(1f);

            Room(8, -10, 17, -2, doorX: 11, doorZ: -2, roof: true);
            Room(8, 2, 17, 10, doorX: 11, doorZ: 2, roof: true);
            Spawn("Bed", 10, -8, ThingDefOf.WoodLog);
            Spawn("Bed", 14, -8, ThingDefOf.WoodLog);
            Spawn("Stool", 14, -5, ThingDefOf.WoodLog);
            Spawn("Table2x2c", 13, 6, ThingDefOf.WoodLog);
            Spawn("ElectricSmithy", 13, 8);
            Spawn("Stool", 13, 4, ThingDefOf.WoodLog);
        }

        private void Interior()
        {
            Fill(-18, -13, 18, 13, TerrainDefOf.FlagstoneSandstone);
            Perimeter(-17, -12, 17, 12);
            Room(-15, -10, -3, -2, doorX: -8, doorZ: -2, roof: true);
            Room(-15, 2, -3, 10, doorX: -8, doorZ: 2, roof: true);
            Room(3, -10, 15, -2, doorX: 8, doorZ: -2, roof: true);
            Room(3, 2, 15, 10, doorX: 8, doorZ: 2, roof: true);

            Spawn("Bed", -12, -7, ThingDefOf.WoodLog);
            Spawn("Bed", -10, -7, ThingDefOf.WoodLog);
            Spawn("Bed", 11, 7, ThingDefOf.WoodLog);
            Spawn("Bed", 13, 7, ThingDefOf.WoodLog);
            Spawn("Table2x2c", -11, 6, ThingDefOf.WoodLog);
            Spawn("ElectricSmithy", 10, -7);
            Spawn("Stool", 10, -5, ThingDefOf.WoodLog);
            for (int side = -1; side <= 1; side += 2)
            {
                Barricade(side * 5, side);
                Barricade(-side, side * 5);
                Spawn("Stool", 10 * side, side, ThingDefOf.WoodLog);
            }
        }

        private void Room(int left, int bottom, int right, int top, int doorX, int doorZ, bool roof)
        {
            Fill(left + 1, bottom + 1, right - 1, top - 1, TerrainDefOf.WoodPlankFloor);
            foreach (IntVec3 cell in Area(left, bottom, right, top).EdgeCells)
            {
                if (cell == Cell(doorX, doorZ))
                    Door(doorX, doorZ);
                else
                    Spawn(ThingDefOf.Wall, cell, ThingDefOf.BlocksGranite);
            }
            if (roof && map != null)
            {
                foreach (IntVec3 cell in Area(left, bottom, right, top))
                    map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            }
        }

        private void Perimeter(int left, int bottom, int right, int top)
        {
            foreach (IntVec3 cell in Area(left, bottom, right, top).EdgeCells)
                Spawn(ThingDefOf.Wall, cell, ThingDefOf.BlocksGranite);
        }

        private void Fill(int left, int bottom, int right, int top, TerrainDef def)
        {
            foreach (IntVec3 cell in Area(left, bottom, right, top))
            {
                if (preview != null)
                    preview.AddTerrain(cell, def);
                else
                    map.terrainGrid.SetTerrain(cell, def);
            }
        }

        private CellRect Area(int left, int bottom, int right, int top) =>
            CellRect.FromLimits(Cell(left, bottom), Cell(right, top));

        private IntVec3 Cell(int x, int z) => center + new IntVec3(x, 0, z);

        private void Wall(int x, int z) => Spawn(ThingDefOf.Wall, Cell(x, z), ThingDefOf.BlocksGranite);
        private void Door(int x, int z) => Spawn("Door", x, z, ThingDefOf.BlocksGranite);
        private void Sandbag(int x, int z) => Spawn(ThingDefOf.Sandbags, Cell(x, z), ThingDefOf.Cloth);
        private void Barricade(int x, int z) => Spawn("Barricade", x, z, ThingDefOf.BlocksGranite);

        private Thing Spawn(string name, int x, int z, ThingDef stuff = null) => Spawn(ThingDef.Named(name), Cell(x, z), stuff);

        private Thing Spawn(ThingDef def, IntVec3 cell, ThingDef stuff)
        {
            if (preview != null)
            {
                preview.AddThing(cell, def, Rot4.North);
                return null;
            }
            Thing thing = ThingMaker.MakeThing(def, stuff ?? GenStuff.DefaultStuffFor(def));
            if (owner != null && def.CanHaveFaction)
                thing.SetFactionDirect(owner);
            return GenSpawn.Spawn(thing, cell, map);
        }
    }
}

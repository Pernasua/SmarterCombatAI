using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace SmarterCombatAI.Brain
{
    internal readonly struct BlueprintCell
    {
        internal BlueprintCell(int x, int z)
        {
            X = x;
            Z = z;
        }

        internal int X { get; }
        internal int Z { get; }
    }

    internal readonly struct BlueprintCellDef
    {
        internal BlueprintCellDef(int x, int z, string defName)
        {
            X = x;
            Z = z;
            DefName = defName;
        }

        internal int X { get; }
        internal int Z { get; }
        internal string DefName { get; }
    }

    internal readonly struct BlueprintThing
    {
        internal BlueprintThing(string defName, string stuff, int x, int z, int rot, string faction,
            bool? powerOn, float? fuelRatio, float? hpRatio, bool open)
        {
            DefName = defName;
            Stuff = stuff;
            X = x;
            Z = z;
            Rot = rot;
            Faction = faction;
            PowerOn = powerOn;
            FuelRatio = fuelRatio;
            HpRatio = hpRatio;
            Open = open;
        }

        internal string DefName { get; }
        internal string Stuff { get; }
        internal int X { get; }
        internal int Z { get; }
        internal int Rot { get; }
        internal string Faction { get; }
        internal bool? PowerOn { get; }
        internal float? FuelRatio { get; }
        internal float? HpRatio { get; }
        internal bool Open { get; }
    }

    /// <summary>Game-free loader for embedded rwsim-map-1 JSON blueprints used by Demo Scenes.</summary>
    internal sealed class DemoMapBlueprint
    {
        private const string ResourcePrefix = "SmarterCombatAI.Resources.DemoMaps.";
        private const string ResourceSuffix = ".json";

        /// <summary>The arena every demo scene had before blueprints could outgrow it.</summary>
        internal const int MinArenaSize = 75;

        /// <summary>Open ground kept between a blueprint and the arena's edge.</summary>
        internal const int ArenaMargin = 4;

        private DemoMapBlueprint(string name, int width, int height, string defaultTerrain,
            IReadOnlyList<BlueprintCellDef> terrain, IReadOnlyList<BlueprintCellDef> roofs,
            IReadOnlyList<BlueprintThing> things, IReadOnlyList<BlueprintCell> defenderCells,
            IReadOnlyList<string> attackerEdges, BlueprintCell? colonyCenter)
        {
            Name = name;
            Width = width;
            Height = height;
            DefaultTerrain = defaultTerrain;
            Terrain = terrain;
            Roofs = roofs;
            Things = things;
            DefenderCells = defenderCells;
            AttackerEdges = attackerEdges;
            ColonyCenter = colonyCenter;
        }

        internal string Name { get; }
        internal int Width { get; }
        internal int Height { get; }
        internal string DefaultTerrain { get; }
        internal IReadOnlyList<BlueprintCellDef> Terrain { get; }
        internal IReadOnlyList<BlueprintCellDef> Roofs { get; }
        internal IReadOnlyList<BlueprintThing> Things { get; }
        internal IReadOnlyList<BlueprintCell> DefenderCells { get; }
        internal IReadOnlyList<string> AttackerEdges { get; }
        internal BlueprintCell? ColonyCenter { get; }

        internal BlueprintCell EffectiveCenter =>
            ColonyCenter ?? new BlueprintCell(Width / 2, Height / 2);

        /// <summary>
        /// Where one raider of a party is aimed when the raid comes in over an edge: two cells inside it, the party
        /// two cells apart and centred on the colony centre's axis. A blueprint that names no edge has its raiders
        /// two cells outside its west side.
        /// </summary>
        internal BlueprintCell AttackerStart(string edge, int index, int count)
        {
            int margin = AttackerEdges.Count > 0 ? 2 : -2;
            BlueprintCell center = EffectiveCenter;
            int along = index * 2 - (count - 1);
            switch (edge)
            {
                case "east": return new BlueprintCell(Width - 1 - margin, center.Z + along);
                case "north": return new BlueprintCell(center.X + along, Height - 1 - margin);
                case "south": return new BlueprintCell(center.X + along, margin);
                default: return new BlueprintCell(margin, center.Z + along);
            }
        }

        /// <summary>The edge of the square arena the blueprint is built in: the usual arena, or one large enough
        /// to keep the margin of open ground on every side.</summary>
        internal int ArenaSize => Math.Max(MinArenaSize, Math.Max(Width, Height) + 2 * ArenaMargin);

        internal static IReadOnlyList<string> ListEmbeddedNames()
        {
            var names = new List<string>();
            Assembly assembly = typeof(DemoMapBlueprint).Assembly;
            foreach (string resource in assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                    !resource.EndsWith(ResourceSuffix, StringComparison.Ordinal))
                {
                    continue;
                }

                int length = resource.Length - ResourcePrefix.Length - ResourceSuffix.Length;
                if (length > 0)
                    names.Add(resource.Substring(ResourcePrefix.Length, length));
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        internal static bool HasEmbedded(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            string resource = ResourcePrefix + name + ResourceSuffix;
            return typeof(DemoMapBlueprint).Assembly.GetManifestResourceInfo(resource) != null;
        }

        internal static DemoMapBlueprint LoadEmbedded(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Blueprint name is required.", nameof(name));

            string resource = ResourcePrefix + name + ResourceSuffix;
            using Stream stream = typeof(DemoMapBlueprint).Assembly.GetManifestResourceStream(resource);
            if (stream == null)
                throw new FileNotFoundException("Embedded demo blueprint not found: " + name, resource);

            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), name + ResourceSuffix);
        }

        internal static DemoMapBlueprint Parse(string text, string file)
        {
            JsonValue root = JsonValue.Parse(text, file);
            string format = root.Member("format").AsString();
            if (!string.Equals(format, "rwsim-map-1", StringComparison.Ordinal))
                throw root.Member("format").Error("expected rwsim-map-1, found " + format);

            string name = root.Member("name").AsString();
            int width = root.Member("width").AsInt();
            int height = root.Member("height").AsInt();
            if (width <= 0 || height <= 0)
                throw root.Error("blueprint dimensions must be positive");

            JsonValue defaultTerrainValue = root.OptionalMember("default_terrain");
            string defaultTerrain = defaultTerrainValue != null && !defaultTerrainValue.IsNull
                ? defaultTerrainValue.AsString()
                : "Soil";

            var terrain = ReadCellDefs(root.OptionalMember("terrain"));
            var roofs = ReadCellDefs(root.OptionalMember("roofs"));
            var things = ReadThings(root.OptionalMember("things"));

            var defenderCells = new List<BlueprintCell>();
            var attackerEdges = new List<string>();
            BlueprintCell? colonyCenter = null;

            JsonValue zones = root.OptionalMember("zones");
            if (zones != null && !zones.IsNull)
            {
                JsonValue defCells = zones.OptionalMember("defender_cells");
                if (defCells != null && !defCells.IsNull)
                {
                    foreach (JsonValue item in defCells.Items)
                        defenderCells.Add(new BlueprintCell(item.Member("x").AsInt(), item.Member("z").AsInt()));
                }

                JsonValue edges = zones.OptionalMember("attacker_edges");
                if (edges != null && !edges.IsNull)
                {
                    foreach (JsonValue edge in edges.Items)
                        attackerEdges.Add(edge.AsString());
                }

                JsonValue center = zones.OptionalMember("colony_center");
                if (center != null && !center.IsNull)
                    colonyCenter = new BlueprintCell(center.Member("x").AsInt(), center.Member("z").AsInt());
            }

            return new DemoMapBlueprint(name, width, height, defaultTerrain, terrain, roofs, things,
                defenderCells, attackerEdges, colonyCenter);
        }

        private static List<BlueprintCellDef> ReadCellDefs(JsonValue array)
        {
            var result = new List<BlueprintCellDef>();
            if (array == null || array.IsNull)
                return result;

            foreach (JsonValue item in array.Items)
            {
                result.Add(new BlueprintCellDef(
                    item.Member("x").AsInt(),
                    item.Member("z").AsInt(),
                    item.Member("def").AsString()));
            }

            return result;
        }

        private static List<BlueprintThing> ReadThings(JsonValue array)
        {
            var result = new List<BlueprintThing>();
            if (array == null || array.IsNull)
                return result;

            foreach (JsonValue item in array.Items)
            {
                JsonValue stuffVal = item.OptionalMember("stuff");
                JsonValue rotVal = item.OptionalMember("rot");
                JsonValue factionVal = item.OptionalMember("faction");
                JsonValue powerVal = item.OptionalMember("power_on");
                JsonValue fuelVal = item.OptionalMember("fuel_ratio");
                JsonValue hpVal = item.OptionalMember("hp_ratio");
                JsonValue openVal = item.OptionalMember("open");

                result.Add(new BlueprintThing(
                    item.Member("def").AsString(),
                    stuffVal != null && !stuffVal.IsNull ? stuffVal.AsString() : null,
                    item.Member("x").AsInt(),
                    item.Member("z").AsInt(),
                    ParseRot(rotVal),
                    factionVal != null && !factionVal.IsNull ? factionVal.AsString() : "neutral",
                    powerVal != null && !powerVal.IsNull ? powerVal.AsBool() : (bool?)null,
                    fuelVal != null && !fuelVal.IsNull ? fuelVal.AsFloat() : (float?)null,
                    hpVal != null && !hpVal.IsNull ? hpVal.AsFloat() : (float?)null,
                    openVal != null && !openVal.IsNull && openVal.AsBool()));
            }

            return result;
        }

        private static int ParseRot(JsonValue rotVal)
        {
            if (rotVal == null || rotVal.IsNull)
                return 0;
            if (rotVal.Kind == JsonKind.Number)
                return rotVal.AsInt() & 3;
            if (rotVal.Kind == JsonKind.String)
            {
                return rotVal.AsString().ToLowerInvariant() switch
                {
                    "north" or "n" => 0,
                    "east" or "e" => 1,
                    "south" or "s" => 2,
                    "west" or "w" => 3,
                    _ => throw rotVal.Error("expected rotation north/east/south/west or 0..3, found " + rotVal.AsString()),
                };
            }

            throw rotVal.Error("expected a rotation string or integer");
        }
    }
}

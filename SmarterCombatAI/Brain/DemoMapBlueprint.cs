#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmarterCombatAI.Brain
{
    internal readonly record struct BlueprintCell(int X, int Z);

    internal readonly record struct BlueprintCellDef(int X, int Z, [property: JsonPropertyName("def")] string DefName);

    internal readonly record struct BlueprintItem([property: JsonPropertyName("def")] string DefName, string? Stuff = null);

    internal sealed class BlueprintThing
    {
        [JsonPropertyName("def")]
        public required string DefName { get; init; }
        public required int X { get; init; }
        public required int Z { get; init; }
        public string? Stuff { get; init; }
        public string Faction { get; init; } = "neutral";
        public bool? PowerOn { get; init; }
        public float? FuelRatio { get; init; }
        public float? HpRatio { get; init; }
        public bool HoldOpen { get; init; }
        [JsonPropertyName("open")]
        public bool InitiallyOpen { get; init; }
        internal bool Open => HoldOpen || InitiallyOpen;
        [JsonConverter(typeof(RotationConverter))]
        public int Rot { get; init; }
        public IReadOnlyList<BlueprintItem> Contents { get; init; } = [];
        public IReadOnlyList<string> StorageAllow { get; init; } = [];

        private sealed class RotationConverter : JsonConverter<int>
        {
            public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int rot))
                    return rot & 3;
                return reader.GetString()?.ToLowerInvariant() switch
                {
                    "north" or "n" => 0,
                    "east" or "e" => 1,
                    "south" or "s" => 2,
                    "west" or "w" => 3,
                    _ => throw new JsonException("Expected a rotation north/east/south/west or 0..3."),
                };
            }

            public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
                writer.WriteNumberValue(value);
        }
    }

    internal sealed class BlueprintZones
    {
        public IReadOnlyList<BlueprintCell> DefenderCells { get; init; } = [];
        public IReadOnlyList<string> AttackerEdges { get; init; } = [];
        public BlueprintCell? ColonyCenter { get; init; }
    }

    /// <summary>One rwsim-map-1 layout shared by the preview and the live match.</summary>
    internal sealed class DemoMapBlueprint
    {
        private const string ResourcePrefix = "SmarterCombatAI.Resources.DemoMaps.";
        private const string ResourceSuffix = ".json";
        internal const int MinArenaSize = 75;
        internal const int ArenaMargin = 4;

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            AllowDuplicateProperties = false,
        };

        public required string Format { get; init; }
        public required string Name { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public string DefaultTerrain { get; init; } = "Soil";
        public bool InVacuum { get; init; }
        public IReadOnlyList<BlueprintCellDef> Terrain { get; init; } = [];
        public IReadOnlyList<BlueprintCellDef> Foundations { get; init; } = [];
        public IReadOnlyList<BlueprintCellDef> Roofs { get; init; } = [];
        public IReadOnlyList<BlueprintThing> Things { get; init; } = [];
        public BlueprintZones Zones { get; init; } = new();
        internal IReadOnlyList<BlueprintCell> DefenderCells => Zones.DefenderCells;
        internal IReadOnlyList<string> AttackerEdges => Zones.AttackerEdges;
        internal BlueprintCell? ColonyCenter => Zones.ColonyCenter;

        internal BlueprintCell EffectiveCenter =>
            ColonyCenter ?? new BlueprintCell(Width / 2, Height / 2);

        internal bool CanFieldTeams(int attackers, int defenders, IEnumerable<BlueprintCell> blocked,
            Predicate<string> canStand)
        {
            // On ground plans with no entry edge the raiders arrive outside the west boundary.
            int needed = defenders + (InVacuum || AttackerEdges.Count > 0 ? attackers : 0);
            return SpawnableCells(blocked, canStand).Count(open => open) >= needed;
        }

        internal bool[] SpawnableCells(IEnumerable<BlueprintCell> blocked, Predicate<string> canStand)
        {
            var open = new bool[Width * Height];
            if (!InVacuum)
            {
                Array.Fill(open, canStand(DefaultTerrain));
                foreach (BlueprintCellDef tile in Terrain)
                    open[tile.Z * Width + tile.X] = canStand(tile.DefName);
            }

            // Floor tiles alone do not create deck in space. A bridge can span otherwise unusable water.
            foreach (BlueprintCellDef tile in Foundations)
                if (tile.DefName == "Substructure" || !InVacuum && tile.DefName == "Bridge")
                    open[tile.Z * Width + tile.X] = true;

            foreach (BlueprintCell cell in blocked)
                if ((uint)cell.X < Width && (uint)cell.Z < Height)
                    open[cell.Z * Width + cell.X] = false;
            return open;
        }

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
            using Stream? stream = typeof(DemoMapBlueprint).Assembly.GetManifestResourceStream(resource);
            if (stream == null)
                throw new FileNotFoundException("Embedded demo blueprint not found: " + name, resource);

            return Read(stream, name + ResourceSuffix);
        }

        internal static DemoMapBlueprint Parse(string text, string file)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            return Read(stream, file);
        }

        internal static DemoMapBlueprint Read(Stream stream, string file)
        {
            try
            {
                var map = JsonSerializer.Deserialize<DemoMapBlueprint>(stream, Json)
                    ?? throw new JsonException("Empty blueprint.");
                map.Validate();
                return map;
            }
            catch (JsonException e)
            {
                throw new ModelFormatException(file, e.Message, e);
            }
        }

        private void Validate()
        {
            if (Format != "rwsim-map-1" || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(DefaultTerrain))
                throw new JsonException("Expected a named rwsim-map-1 blueprint with a default terrain.");

            // Bound allocations for imported maps by the largest arena in RimWorld's map size menu.
            const int maxSide = 400 - ArenaMargin * 2;
            if (Width is <= 0 or > maxSide || Height is <= 0 or > maxSide)
                throw new JsonException($"Blueprint dimensions must be between 1 and {maxSide}.");

            void CheckCell(int x, int z)
            {
                if (x < 0 || x >= Width || z < 0 || z >= Height)
                    throw new JsonException($"Cell ({x}, {z}) falls outside the {Width} x {Height} blueprint.");
            }

            foreach (BlueprintCellDef tile in Terrain.Concat(Foundations).Concat(Roofs))
            {
                CheckCell(tile.X, tile.Z);
                if (string.IsNullOrWhiteSpace(tile.DefName))
                    throw new JsonException("Map tiles must name a definition.");
            }
            foreach (BlueprintThing thing in Things)
            {
                if (thing == null || string.IsNullOrWhiteSpace(thing.DefName) ||
                    thing.Contents.Any(t => string.IsNullOrWhiteSpace(t.DefName)) ||
                    thing.StorageAllow.Any(string.IsNullOrWhiteSpace))
                    throw new JsonException("Map objects and stored items must name a definition.");
                CheckCell(thing.X, thing.Z);
            }
            CheckCell(EffectiveCenter.X, EffectiveCenter.Z);
            foreach (BlueprintCell post in DefenderCells)
                CheckCell(post.X, post.Z);
            foreach (string edge in AttackerEdges)
                if (edge is not ("west" or "east" or "north" or "south"))
                    throw new JsonException("Unknown attacker edge: " + edge);
        }
    }
}

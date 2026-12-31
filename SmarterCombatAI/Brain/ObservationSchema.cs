using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// How a field encodes its raw value v (the simulator's sim/env/include/rwsim/env/observation.hpp).
    /// </summary>
    public enum FieldTransform
    {
        /// <summary>One column: v * scale.</summary>
        Linear,

        /// <summary>One column: log1p(max(v, 0) * scale).</summary>
        Log1p,

        /// <summary>One column: 1 or 0.</summary>
        Flag,

        /// <summary>One column per label: 1 in the column of the index, all 0 for none.</summary>
        OneHot,

        /// <summary>One column per label: 1 where the bit is set.</summary>
        MultiHot,

        /// <summary>Two columns: log1p(max(t, 0) / 60), and 1 when t &gt; 0.</summary>
        Ticks,

        /// <summary>
        /// Five columns for an offset (dx, dz) from the deciding pawn: dx / 40, dz / 40, log1p(distance),
        /// dx / distance, dz / distance (the last two 0 at distance 0).
        /// </summary>
        RelPos,
    }

    /// <summary>One field of a family's row.</summary>
    public sealed class SchemaField
    {
        internal SchemaField(string name, int column, int width, FieldTransform transform, float scale,
            int sinceVersion, IReadOnlyList<string> labels, int baseColumn)
        {
            Name = name;
            Column = column;
            Width = width;
            Transform = transform;
            Scale = scale;
            SinceVersion = sinceVersion;
            Labels = labels;
            BaseColumn = baseColumn;
        }

        public string Name { get; }

        /// <summary>The field's first column within its family's row (the JSON's <c>offset</c>).</summary>
        public int Column { get; }

        public int Width { get; }

        public FieldTransform Transform { get; }

        public float Scale { get; }

        /// <summary>The schema version that added the field (1 when the document does not say).</summary>
        public int SinceVersion { get; }

        /// <summary>The column names of a one-hot or multi-hot field; empty for the others.</summary>
        public IReadOnlyList<string> Labels { get; }

        /// <summary>
        /// The field's column in the base schema's row (<see cref="ObservationSchema.Base"/>), -1 when the
        /// base lacks it or the schema has no base.
        /// </summary>
        public int BaseColumn { get; }
    }

    /// <summary>A family's rows, width and place in the buffers.</summary>
    public sealed class FamilyLayout
    {
        internal FamilyLayout(int rows, int width, int featureOffset, int maskOffset)
        {
            Rows = rows;
            Width = width;
            FeatureOffset = featureOffset;
            MaskOffset = maskOffset;
        }

        /// <summary>The family's row count (the JSON's <c>max_rows</c>).</summary>
        public int Rows { get; }

        /// <summary>Floats per row.</summary>
        public int Width { get; }

        /// <summary>The family's first float in the feature buffer.</summary>
        public int FeatureOffset { get; }

        /// <summary>The family's first row flag in the token mask.</summary>
        public int MaskOffset { get; }
    }

    /// <summary>
    /// A token family: rows of one kind of entity (self, teammates, enemies, candidate cells and so on),
    /// filled from row 0, each present row flagged 1 in the token mask.
    /// </summary>
    public sealed class SchemaFamily
    {
        private readonly Dictionary<string, SchemaField> fieldsByName;

        internal SchemaFamily(string name, int sinceVersion, FamilyLayout layout, FamilyLayout baseLayout,
            List<SchemaField> fields)
        {
            Name = name;
            SinceVersion = sinceVersion;
            Layout = layout;
            BaseLayout = baseLayout;
            Fields = fields;
            fieldsByName = new Dictionary<string, SchemaField>(fields.Count, StringComparer.Ordinal);
            foreach (SchemaField field in fields)
            {
                fieldsByName.Add(field.Name, field);
            }
        }

        public string Name { get; }

        public int SinceVersion { get; }

        public FamilyLayout Layout { get; }

        public int Rows => Layout.Rows;

        public int Width => Layout.Width;

        public int FeatureOffset => Layout.FeatureOffset;

        public int MaskOffset => Layout.MaskOffset;

        /// <summary>The family's layout in the base schema, or null when the base lacks the family.</summary>
        public FamilyLayout BaseLayout { get; }

        /// <summary>The fields in column order; together they cover the row exactly.</summary>
        public IReadOnlyList<SchemaField> Fields { get; }

        /// <summary>The feature-buffer index of a row's first float.</summary>
        public int RowFeatureOffset(int row)
        {
            if (row < 0 || row >= Rows)
            {
                throw new ArgumentOutOfRangeException(nameof(row), row, "family " + Name + " has " + Rows + " rows");
            }

            return FeatureOffset + row * Width;
        }

        public bool TryGetField(string name, out SchemaField field)
        {
            return fieldsByName.TryGetValue(name, out field);
        }

        public SchemaField Field(string name)
        {
            if (!fieldsByName.TryGetValue(name, out SchemaField field))
            {
                throw new KeyNotFoundException("family " + Name + " has no field " + name);
            }

            return field;
        }
    }

    /// <summary>A run of a pointer head's slots that one family's rows fill, in row order.</summary>
    public sealed class TargetSlotRange
    {
        internal TargetSlotRange(string family, int firstSlot, int rows)
        {
            Family = family;
            FirstSlot = firstSlot;
            Rows = rows;
        }

        public string Family { get; }

        public int FirstSlot { get; }

        public int Rows { get; }
    }

    /// <summary>
    /// The action mask's layout: the kind flags, then each head's legal flags (formats.md,
    /// rwsim-obs-schema-2 "actions"). An attack option is target_slot * verb slot count + verb_slot;
    /// Use ability's first-target flags are ability_row * target1 size + target_slot, its second-target
    /// flags ability_row * target2 size + ability_cell_row.
    /// </summary>
    public sealed class ActionLayout
    {
        internal ActionLayout() { }

        public IReadOnlyList<string> Kinds { get; internal set; }

        public int KindOffset { get; internal set; }

        public int KindSize => Kinds.Count;

        public int MoveOffset { get; internal set; }

        public int MoveSize { get; internal set; }

        public string MoveFamily { get; internal set; }

        public int AttackOffset { get; internal set; }

        public int AttackSize { get; internal set; }

        public IReadOnlyList<string> VerbSlots { get; internal set; }

        public IReadOnlyList<TargetSlotRange> AttackTargetSlots { get; internal set; }

        public int AbilityOffset { get; internal set; }

        /// <summary>The ability rows Use ability chooses from; 0 for a schema without Use ability (v1).</summary>
        public int AbilitySize { get; internal set; }

        public string AbilityFamily { get; internal set; }

        public int AbilityTarget1Offset { get; internal set; }

        /// <summary>First-target slots per ability row.</summary>
        public int AbilityTarget1Size { get; internal set; }

        public IReadOnlyList<TargetSlotRange> AbilityTarget1Slots { get; internal set; }

        public int AbilityTarget2Offset { get; internal set; }

        /// <summary>Second-target slots per ability row (the destination of a dual-target ability).</summary>
        public int AbilityTarget2Size { get; internal set; }

        public string AbilityTarget2Family { get; internal set; }

        public bool HasAbilities => AbilitySize > 0;

        /// <summary>Attack target slots, every range together (enemy, structure, cell_target rows).</summary>
        public int AttackTargetCount { get; internal set; }

        /// <summary>The kind's index by name (continue, idle, move, attack, use_ability).</summary>
        public int KindIndex(string name)
        {
            for (int i = 0; i < Kinds.Count; i++)
            {
                if (Kinds[i] == name)
                {
                    return i;
                }
            }

            throw new KeyNotFoundException("the schema has no action kind " + name);
        }
    }

    /// <summary>The sizes of the schema an observation projects onto (v1 for v2, v2 for v4, v3_ce for v4_ce).</summary>
    public sealed class BaseSchema
    {
        internal BaseSchema(string name, int featureSize, int tokenMaskSize, int actionMaskSize)
        {
            Name = name;
            FeatureSize = featureSize;
            TokenMaskSize = tokenMaskSize;
            ActionMaskSize = actionMaskSize;
        }

        public string Name { get; }

        public int FeatureSize { get; }

        public int TokenMaskSize { get; }

        public int ActionMaskSize { get; }
    }

    /// <summary>
    /// An observation schema as the simulator publishes it (<c>rwsim_env_schema_json</c>;
    /// rwsim-obs-schema-2 to -15): the feature buffer's token families
    /// and every field's column, width, transform and scale, the token mask and the action mask layouts.
    /// </summary>
    /// <remarks>
    /// Reading checks what formats.md promises: families back to back in both buffers, fields covering
    /// each row exactly, label counts, and an action mask whose heads fit the families they point into.
    /// </remarks>
    public sealed class ObservationSchema
    {
        private static readonly string[] KnownTopLevel =
        {
            "format", "version", "feature_size", "token_mask_size", "action_mask_size", "families", "actions",
            "candidate_generators", "ability_cell_generators", "ability_target_modes", "ability_effect_families",
        };

        private readonly Dictionary<string, SchemaFamily> familiesByName;

        private ObservationSchema(string format, int version, int featureSize, int tokenMaskSize, int actionMaskSize,
            BaseSchema baseSchema, List<SchemaFamily> families, ActionLayout actions, Dictionary<string, List<string>> nameLists)
        {
            Format = format;
            Version = version;
            FeatureSize = featureSize;
            TokenMaskSize = tokenMaskSize;
            ActionMaskSize = actionMaskSize;
            Base = baseSchema;
            Families = families;
            Actions = actions;
            CandidateGenerators = nameLists["candidate_generators"];
            AbilityCellGenerators = nameLists["ability_cell_generators"];
            AbilityTargetModes = nameLists["ability_target_modes"];
            AbilityEffectFamilies = nameLists["ability_effect_families"];
            familiesByName = new Dictionary<string, SchemaFamily>(families.Count, StringComparer.Ordinal);
            foreach (SchemaFamily family in families)
            {
                familiesByName.Add(family.Name, family);
            }

            // Gear folds mounted guns into enemy DPS and counts ready native abilities.
            // The DLC layouts add individual details about those same attacks.
            SupportsNativeAttacks = TryGetFamily("enemy", out SchemaFamily enemy)
                && enemy.TryGetField("their_dps", out _)
                && enemy.TryGetField("ready_abilities_count", out _);
        }

        /// <summary>The document's format, such as <c>rwsim-obs-schema-4</c>.</summary>
        public string Format { get; }

        public int Version { get; }

        /// <summary>Floats per decision in the feature buffer.</summary>
        public int FeatureSize { get; }

        /// <summary>Bytes per decision in the token mask, one per family row.</summary>
        public int TokenMaskSize { get; }

        /// <summary>Bytes per decision in the action mask.</summary>
        public int ActionMaskSize { get; }

        /// <summary>The schema this one projects onto, or null (schema v1 has none).</summary>
        public BaseSchema Base { get; }

        /// <summary>The families in buffer order.</summary>
        public IReadOnlyList<SchemaFamily> Families { get; }

        public ActionLayout Actions { get; }

        /// <summary>The candidate generator names in bit order.</summary>
        public IReadOnlyList<string> CandidateGenerators { get; }

        public IReadOnlyList<string> AbilityCellGenerators { get; }

        public IReadOnlyList<string> AbilityTargetModes { get; }

        public IReadOnlyList<string> AbilityEffectFamilies { get; }

        public bool SupportsNativeAttacks { get; }

        public bool TryGetFamily(string name, out SchemaFamily family)
        {
            return familiesByName.TryGetValue(name, out family);
        }

        public SchemaFamily Family(string name)
        {
            if (!familiesByName.TryGetValue(name, out SchemaFamily family))
            {
                throw new KeyNotFoundException("the schema has no family " + name);
            }

            return family;
        }

        public static ObservationSchema ReadFile(string path)
        {
            string text;
            try
            {
                text = File.ReadAllText(path, new UTF8Encoding(false, true));
            }
            catch (IOException e)
            {
                throw new ModelFormatException(path, "cannot read the schema: " + e.Message, e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new ModelFormatException(path, "cannot read the schema: " + e.Message, e);
            }
            catch (DecoderFallbackException e)
            {
                throw new ModelFormatException(path, "the schema is not UTF-8: " + e.Message, e);
            }

            return Parse(text, path);
        }

        public static ObservationSchema Parse(string json, string file)
        {
            JsonValue root = JsonValue.Parse(json, file);
            string format = root.Member("format").AsString();
            if (!format.StartsWith("rwsim-obs-schema-", StringComparison.Ordinal))
            {
                throw root.Member("format").Error("not an observation schema (" + format + ")");
            }

            int version = Positive(root.Member("version"));
            int featureSize = Positive(root.Member("feature_size"));
            int tokenMaskSize = Positive(root.Member("token_mask_size"));
            int actionMaskSize = Positive(root.Member("action_mask_size"));

            BaseSchema baseSchema = ReadBase(root);
            List<SchemaFamily> families = ReadFamilies(root.Member("families"), baseSchema);
            CheckBuffers(root, families, featureSize, tokenMaskSize);

            var nameLists = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string listName in new[] { "candidate_generators", "ability_cell_generators", "ability_target_modes", "ability_effect_families" })
            {
                // Schema v1 names its candidate generators only.
                JsonValue list = root.OptionalMember(listName);
                nameLists[listName] = list == null ? new List<string>() : list.AsStringList();
            }

            var familyLookup = new Dictionary<string, SchemaFamily>(StringComparer.Ordinal);
            foreach (SchemaFamily family in families)
            {
                familyLookup[family.Name] = family;
            }

            ActionLayout actions = ReadActions(root.Member("actions"), familyLookup, actionMaskSize);
            return new ObservationSchema(format, version, featureSize, tokenMaskSize, actionMaskSize, baseSchema,
                families, actions, nameLists);
        }

        // The base projection is the one top-level object member besides the known ones: "v1" in schema
        // v2, "v2" in v3_ce and v4, "v3_ce" in v4_ce. Its name also keys each family's base layout and,
        // with "_offset", each field's base column.
        private static BaseSchema ReadBase(JsonValue root)
        {
            BaseSchema found = null;
            foreach (KeyValuePair<string, JsonValue> member in root.Members)
            {
                if (Array.IndexOf(KnownTopLevel, member.Key) >= 0)
                {
                    continue;
                }

                if (member.Value.Kind != JsonValueKind.Object || !member.Value.HasMember("feature_size"))
                {
                    throw member.Value.Error("unknown member");
                }

                if (found != null)
                {
                    throw member.Value.Error("a second base schema (the first is " + found.Name + ")");
                }

                found = new BaseSchema(member.Key, Positive(member.Value.Member("feature_size")),
                    Positive(member.Value.Member("token_mask_size")), Positive(member.Value.Member("action_mask_size")));
            }

            return found;
        }

        private static List<SchemaFamily> ReadFamilies(JsonValue list, BaseSchema baseSchema)
        {
            var families = new List<SchemaFamily>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonValue item in list.Items)
            {
                string name = item.Member("name").AsString();
                if (!names.Add(name))
                {
                    throw item.Error("family " + name + " appears twice");
                }

                // Schema v1 reserves the ability family with no rows and no width.
                var layout = new FamilyLayout(NonNegative(item.Member("max_rows")), NonNegative(item.Member("width")),
                    NonNegative(item.Member("feature_offset")), NonNegative(item.Member("mask_offset")));
                if (layout.Rows > 0 && layout.Width == 0)
                {
                    throw item.Member("width").Error("family " + name + " has rows but no width");
                }

                FamilyLayout baseLayout = null;
                if (baseSchema != null)
                {
                    JsonValue baseItem = item.Member(baseSchema.Name);
                    if (!baseItem.IsNull)
                    {
                        baseLayout = new FamilyLayout(NonNegative(baseItem.Member("max_rows")), NonNegative(baseItem.Member("width")),
                            NonNegative(baseItem.Member("feature_offset")), NonNegative(baseItem.Member("mask_offset")));
                    }
                }

                int sinceVersion = item.HasMember("since_version") ? Positive(item.Member("since_version")) : 1;
                List<SchemaField> fields = ReadFields(item.Member("fields"), layout.Width, baseSchema);
                families.Add(new SchemaFamily(name, sinceVersion, layout, baseLayout, fields));
            }

            if (families.Count == 0)
            {
                throw list.Error("no families");
            }

            return families;
        }

        private static List<SchemaField> ReadFields(JsonValue list, int rowWidth, BaseSchema baseSchema)
        {
            var fields = new List<SchemaField>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            int nextColumn = 0;
            foreach (JsonValue item in list.Items)
            {
                string name = item.Member("name").AsString();
                if (!names.Add(name))
                {
                    throw item.Error("field " + name + " appears twice");
                }

                int column = NonNegative(item.Member("offset"));
                int width = Positive(item.Member("width"));
                if (column != nextColumn)
                {
                    throw item.Error("field " + name + " starts at column " + column + ", not " + nextColumn
                        + " where the previous field ends");
                }

                nextColumn = column + width;
                FieldTransform transform = ParseTransform(item.Member("transform"));
                float scale = item.Member("scale").AsFloat();

                IReadOnlyList<string> labels = Array.Empty<string>();
                JsonValue labelList = item.OptionalMember("labels");
                if (labelList != null)
                {
                    labels = labelList.AsStringList();
                }

                CheckFieldWidth(item, name, transform, width, labels.Count);
                int sinceVersion = item.HasMember("since_version") ? Positive(item.Member("since_version")) : 1;
                int baseColumn = -1;
                if (baseSchema != null)
                {
                    baseColumn = item.Member(baseSchema.Name + "_offset").AsInt();
                    if (baseColumn < -1)
                    {
                        throw item.Error("bad base column " + baseColumn);
                    }
                }

                fields.Add(new SchemaField(name, column, width, transform, scale, sinceVersion, labels, baseColumn));
            }

            if (nextColumn != rowWidth)
            {
                throw list.Error("the fields cover " + nextColumn + " columns of a " + rowWidth + "-wide row");
            }

            return fields;
        }

        private static FieldTransform ParseTransform(JsonValue value)
        {
            string name = value.AsString();
            switch (name)
            {
                case "linear": return FieldTransform.Linear;
                case "log1p": return FieldTransform.Log1p;
                case "flag": return FieldTransform.Flag;
                case "one_hot": return FieldTransform.OneHot;
                case "multi_hot": return FieldTransform.MultiHot;
                case "ticks": return FieldTransform.Ticks;
                case "rel_pos": return FieldTransform.RelPos;
                default: throw value.Error("unknown transform " + name);
            }
        }

        private static void CheckFieldWidth(JsonValue item, string name, FieldTransform transform, int width, int labelCount)
        {
            int expected;
            switch (transform)
            {
                case FieldTransform.OneHot:
                case FieldTransform.MultiHot:
                    expected = labelCount;
                    break;
                case FieldTransform.Ticks:
                    expected = 2;
                    break;
                case FieldTransform.RelPos:
                    expected = 5;
                    break;
                default:
                    expected = 1;
                    break;
            }

            if (width != expected)
            {
                throw item.Error("field " + name + " is " + width + " wide; its transform needs " + expected);
            }

            bool labelled = transform == FieldTransform.OneHot || transform == FieldTransform.MultiHot;
            if (!labelled && labelCount != 0)
            {
                throw item.Error("field " + name + " has labels but is not one-hot or multi-hot");
            }
        }

        private static void CheckBuffers(JsonValue root, List<SchemaFamily> families, int featureSize, int tokenMaskSize)
        {
            int nextFeature = 0;
            int nextMask = 0;
            foreach (SchemaFamily family in families)
            {
                if (family.FeatureOffset != nextFeature || family.MaskOffset != nextMask)
                {
                    throw root.Member("families").Error("family " + family.Name + " starts at feature " + family.FeatureOffset
                        + " and mask " + family.MaskOffset + ", not " + nextFeature + " and " + nextMask + " where the previous family ends");
                }

                nextFeature += family.Rows * family.Width;
                nextMask += family.Rows;
            }

            if (nextFeature != featureSize || nextMask != tokenMaskSize)
            {
                throw root.Error("the families fill " + nextFeature + " floats and " + nextMask + " mask bytes, but the schema declares "
                    + featureSize + " and " + tokenMaskSize);
            }
        }

        private static ActionLayout ReadActions(JsonValue actions, Dictionary<string, SchemaFamily> families, int actionMaskSize)
        {
            var layout = new ActionLayout();
            layout.Kinds = actions.Member("kinds").AsStringList();
            layout.KindOffset = NonNegative(actions.Member("kind_offset"));
            layout.MoveOffset = NonNegative(actions.Member("move_offset"));
            layout.MoveSize = Positive(actions.Member("move_size"));
            layout.MoveFamily = actions.Member("move_family").AsString();
            layout.AttackOffset = NonNegative(actions.Member("attack_offset"));
            layout.AttackSize = Positive(actions.Member("attack_size"));
            layout.VerbSlots = actions.Member("verb_slots").AsStringList();
            layout.AttackTargetSlots = ReadSlotRanges(actions.Member("attack_target_slots"), families);

            // Every schema names the five kinds; v1 has no Use ability heads and keeps the kind masked.
            string[] expectedKinds = { "continue", "idle", "move", "attack", "use_ability" };
            bool hasAbilities = actions.HasMember("ability_size");
            if (layout.Kinds.Count != expectedKinds.Length)
            {
                throw actions.Member("kinds").Error("expected " + expectedKinds.Length + " kinds, found " + layout.Kinds.Count);
            }

            for (int i = 0; i < expectedKinds.Length; i++)
            {
                if (layout.Kinds[i] != expectedKinds[i])
                {
                    throw actions.Member("kinds").Error("kind " + i + " is " + layout.Kinds[i] + ", not " + expectedKinds[i]);
                }
            }

            int targetCount = 0;
            foreach (TargetSlotRange range in layout.AttackTargetSlots)
            {
                targetCount += range.Rows;
            }

            layout.AttackTargetCount = targetCount;
            if (layout.VerbSlots.Count == 0 || layout.AttackSize != targetCount * layout.VerbSlots.Count)
            {
                throw actions.Member("attack_size").Error("attack_size " + layout.AttackSize + " is not " + targetCount
                    + " target slots times " + layout.VerbSlots.Count + " verb slots");
            }

            RequireRows(actions.Member("move_family"), families, layout.MoveFamily, layout.MoveSize);
            Contiguous(actions, "kind_offset", 0, layout.KindOffset);
            Contiguous(actions, "move_offset", layout.KindOffset + layout.KindSize, layout.MoveOffset);
            Contiguous(actions, "attack_offset", layout.MoveOffset + layout.MoveSize, layout.AttackOffset);
            int end = layout.AttackOffset + layout.AttackSize;

            if (hasAbilities)
            {
                layout.AbilityOffset = NonNegative(actions.Member("ability_offset"));
                layout.AbilitySize = Positive(actions.Member("ability_size"));
                layout.AbilityFamily = actions.Member("ability_family").AsString();
                layout.AbilityTarget1Offset = NonNegative(actions.Member("ability_target1_offset"));
                layout.AbilityTarget1Size = Positive(actions.Member("ability_target1_size"));
                layout.AbilityTarget1Slots = ReadSlotRanges(actions.Member("ability_target1_slots"), families);
                layout.AbilityTarget2Offset = NonNegative(actions.Member("ability_target2_offset"));
                layout.AbilityTarget2Size = Positive(actions.Member("ability_target2_size"));
                layout.AbilityTarget2Family = actions.Member("ability_target2_family").AsString();

                RequireRows(actions.Member("ability_family"), families, layout.AbilityFamily, layout.AbilitySize);
                RequireRows(actions.Member("ability_target2_family"), families, layout.AbilityTarget2Family, layout.AbilityTarget2Size);
                int target1Count = 0;
                foreach (TargetSlotRange range in layout.AbilityTarget1Slots)
                {
                    target1Count += range.Rows;
                }

                if (target1Count != layout.AbilityTarget1Size)
                {
                    throw actions.Member("ability_target1_slots").Error("the slots fill " + target1Count + " of "
                        + layout.AbilityTarget1Size + " first targets");
                }

                Contiguous(actions, "ability_offset", end, layout.AbilityOffset);
                Contiguous(actions, "ability_target1_offset", layout.AbilityOffset + layout.AbilitySize, layout.AbilityTarget1Offset);
                Contiguous(actions, "ability_target2_offset",
                    layout.AbilityTarget1Offset + layout.AbilitySize * layout.AbilityTarget1Size, layout.AbilityTarget2Offset);
                end = layout.AbilityTarget2Offset + layout.AbilitySize * layout.AbilityTarget2Size;
            }
            else
            {
                layout.AbilityOffset = end;
                layout.AbilityTarget1Offset = end;
                layout.AbilityTarget2Offset = end;
                layout.AbilityTarget1Slots = Array.Empty<TargetSlotRange>();
            }

            if (end != actionMaskSize)
            {
                throw actions.Error("the action heads fill " + end + " mask bytes, but the schema declares " + actionMaskSize);
            }

            return layout;
        }

        private static List<TargetSlotRange> ReadSlotRanges(JsonValue list, Dictionary<string, SchemaFamily> families)
        {
            var ranges = new List<TargetSlotRange>();
            int nextSlot = 0;
            foreach (JsonValue item in list.Items)
            {
                var range = new TargetSlotRange(item.Member("family").AsString(), NonNegative(item.Member("first_slot")),
                    Positive(item.Member("rows")));
                if (range.FirstSlot != nextSlot)
                {
                    throw item.Error("slot range of " + range.Family + " starts at " + range.FirstSlot + ", not " + nextSlot);
                }

                RequireRows(item.Member("family"), families, range.Family, range.Rows);
                nextSlot += range.Rows;
                ranges.Add(range);
            }

            return ranges;
        }

        private static void RequireRows(JsonValue at, Dictionary<string, SchemaFamily> families, string family, int rows)
        {
            if (!families.TryGetValue(family, out SchemaFamily found))
            {
                throw at.Error("no family " + family);
            }

            if (found.Rows != rows)
            {
                throw at.Error("family " + family + " has " + found.Rows + " rows, not the " + rows + " the action mask gives it");
            }
        }

        private static void Contiguous(JsonValue actions, string member, int expected, int actual)
        {
            if (actual != expected)
            {
                throw actions.Member(member).Error(member + " is " + actual + ", not " + expected
                    + " where the previous head ends");
            }
        }

        private static int Positive(JsonValue value)
        {
            int result = value.AsInt();
            if (result <= 0)
            {
                throw value.Error("expected a positive integer, found " + result.ToString(CultureInfo.InvariantCulture));
            }

            return result;
        }

        private static int NonNegative(JsonValue value)
        {
            int result = value.AsInt();
            if (result < 0)
            {
                throw value.Error("expected a non-negative integer, found " + result.ToString(CultureInfo.InvariantCulture));
            }

            return result;
        }
    }
}

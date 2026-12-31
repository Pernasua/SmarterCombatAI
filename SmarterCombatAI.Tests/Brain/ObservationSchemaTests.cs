using System.Collections.Generic;
using System.Linq;
using SmarterCombatAI.Brain;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public class ObservationSchemaTests
    {
        private static readonly string[] FamilyOrder =
        {
            "self", "context", "verb", "teammate", "enemy", "structure", "hazard", "cell_target", "candidate", "ability", "ability_cell",
        };

        [Fact]
        public void ReadsSchemaV2()
        {
            ObservationSchema schema = TestData.Schema("schema_v2.json");

            Assert.Equal("rwsim-obs-schema-2", schema.Format);
            Assert.Equal(2, schema.Version);
            Assert.Equal(6256, schema.FeatureSize);
            Assert.Equal(139, schema.TokenMaskSize);
            Assert.Equal(893, schema.ActionMaskSize);
            Assert.Equal("v1", schema.Base.Name);
            Assert.Equal(new[] { 4430, 99, 117 }, new[] { schema.Base.FeatureSize, schema.Base.TokenMaskSize, schema.Base.ActionMaskSize });

            Assert.Equal(FamilyOrder, schema.Families.Select(f => f.Name));
            AssertLayout(schema, "self", 1, 70, 0, 0);
            AssertLayout(schema, "context", 1, 36, 70, 1);
            AssertLayout(schema, "verb", 2, 23, 106, 2);
            AssertLayout(schema, "teammate", 15, 88, 152, 4);
            AssertLayout(schema, "enemy", 16, 86, 1472, 19);
            AssertLayout(schema, "structure", 16, 34, 2848, 35);
            AssertLayout(schema, "hazard", 8, 27, 3392, 51);
            AssertLayout(schema, "cell_target", 8, 9, 3608, 59);
            AssertLayout(schema, "candidate", 32, 41, 3680, 67);
            AssertLayout(schema, "ability", 8, 34, 4992, 99);
            AssertLayout(schema, "ability_cell", 32, 31, 5264, 107);
            Assert.Equal(320, schema.Families.Sum(f => f.Fields.Count));

            // The v1 projection: v1's ability family is reserved with no rows, ability_cell is v2's.
            Assert.Equal(53, schema.Family("self").BaseLayout.Width);
            Assert.Equal(0, schema.Family("ability").BaseLayout.Rows);
            Assert.Null(schema.Family("ability_cell").BaseLayout);
            Assert.Equal(2, schema.Family("ability_cell").SinceVersion);
            Assert.Equal(152 + 14 * 88, schema.Family("teammate").RowFeatureOffset(14));
        }

        [Fact]
        public void ReadsEveryKindOfField()
        {
            SchemaFamily self = TestData.Schema("schema_v2.json").Family("self");

            AssertField(self.Field("summary_health"), 0, 1, FieldTransform.Linear, 1f, 1, 0);
            AssertField(self.Field("ticks_to_death_by_blood_loss"), 7, 2, FieldTransform.Ticks, 1f / 60f, 1, 7);
            AssertField(self.Field("intent_target"), 36, 5, FieldTransform.RelPos, 0.025f, 1, 36);
            AssertField(self.Field("drug_buff_ticks_left"), 59, 2, FieldTransform.Ticks, 1f / 60f, 2, -1);

            SchemaField stance = self.Field("stance");
            AssertField(stance, 10, 3, FieldTransform.OneHot, 1f, 1, 10);
            Assert.Equal(new[] { "mobile", "warmup", "cooldown" }, stance.Labels);
            Assert.Empty(self.Field("summary_health").Labels);

            SchemaField effects = TestData.Schema("schema_v2.json").Family("ability").Field("effects");
            Assert.Equal(FieldTransform.MultiHot, effects.Transform);
            Assert.Equal(12, effects.Width);
            Assert.Equal("firefoam", effects.Labels[11]);

            Assert.Equal(FieldTransform.Flag, TestData.Schema("schema_v4.json").Family("self").Field("is_on_fire").Transform);
            Assert.Equal(FieldTransform.Log1p, TestData.Schema("schema_v4.json").Family("ability").Field("weapon_dps").Transform);
            Assert.False(self.TryGetField("no_such_field", out _));
        }

        [Fact]
        public void ReadsTheActionMaskLayout()
        {
            ActionLayout actions = TestData.Schema("schema_v2.json").Actions;

            Assert.Equal(new[] { "continue", "idle", "move", "attack", "use_ability" }, actions.Kinds);
            Assert.Equal(4, actions.KindIndex("use_ability"));
            Assert.Equal(0, actions.KindOffset);
            Assert.Equal(new[] { 5, 32 }, new[] { actions.MoveOffset, actions.MoveSize });
            Assert.Equal("candidate", actions.MoveFamily);
            Assert.Equal(new[] { 37, 80, 40 }, new[] { actions.AttackOffset, actions.AttackSize, actions.AttackTargetCount });
            Assert.Equal(new[] { "primary", "melee" }, actions.VerbSlots);
            Assert.Equal(new[] { "enemy:0:16", "structure:16:16", "cell_target:32:8" }, Describe(actions.AttackTargetSlots));
            Assert.True(actions.HasAbilities);
            Assert.Equal(new[] { 117, 8 }, new[] { actions.AbilityOffset, actions.AbilitySize });
            Assert.Equal("ability", actions.AbilityFamily);
            Assert.Equal(new[] { 125, 64 }, new[] { actions.AbilityTarget1Offset, actions.AbilityTarget1Size });
            Assert.Equal(new[] { "self:0:1", "teammate:1:15", "enemy:16:16", "ability_cell:32:32" }, Describe(actions.AbilityTarget1Slots));
            Assert.Equal(new[] { 637, 32 }, new[] { actions.AbilityTarget2Offset, actions.AbilityTarget2Size });
            Assert.Equal("ability_cell", actions.AbilityTarget2Family);
        }

        [Fact]
        public void ReadsTheNameLists()
        {
            ObservationSchema schema = TestData.Schema("schema_v2.json");

            Assert.Equal(12, schema.CandidateGenerators.Count);
            Assert.Equal("current", schema.CandidateGenerators[0]);
            Assert.Equal("random", schema.CandidateGenerators[11]);
            Assert.Equal(10, schema.AbilityCellGenerators.Count);
            Assert.Equal("dual_pawn_to_cell", schema.AbilityTargetModes[5]);
            Assert.Equal(12, schema.AbilityEffectFamilies.Count);
        }

        [Fact]
        public void ReadsSchemaV4WithTheWeaponOrders()
        {
            ObservationSchema schema = TestData.Schema("schema_v4.json");

            Assert.Equal("rwsim-obs-schema-4", schema.Format);
            Assert.Equal(4, schema.Version);
            Assert.Equal(new[] { 6556, 139, 893 }, new[] { schema.FeatureSize, schema.TokenMaskSize, schema.ActionMaskSize });
            Assert.Equal("v2", schema.Base.Name);
            Assert.Equal(new[] { 6256, 139, 893 }, new[] { schema.Base.FeatureSize, schema.Base.TokenMaskSize, schema.Base.ActionMaskSize });

            Assert.Equal(FamilyOrder, schema.Families.Select(f => f.Name));
            AssertLayout(schema, "self", 1, 75, 0, 0);
            AssertLayout(schema, "context", 1, 36, 75, 1);
            AssertLayout(schema, "verb", 2, 23, 111, 2);
            AssertLayout(schema, "teammate", 15, 89, 157, 4);
            AssertLayout(schema, "enemy", 16, 86, 1492, 19);
            AssertLayout(schema, "structure", 16, 34, 2868, 35);
            AssertLayout(schema, "hazard", 8, 27, 3412, 51);
            AssertLayout(schema, "cell_target", 8, 9, 3628, 59);
            AssertLayout(schema, "candidate", 32, 41, 3700, 67);
            AssertLayout(schema, "ability", 8, 45, 5012, 99);
            AssertLayout(schema, "ability_cell", 32, 37, 5372, 107);
            Assert.Equal(341, schema.Families.Sum(f => f.Fields.Count));

            // v4 keeps every v2 column and appends its fields with no v2 column.
            Assert.Equal(34, schema.Family("ability").BaseLayout.Width);
            AssertField(schema.Family("self").Field("drug_buff_ticks_left"), 59, 2, FieldTransform.Ticks, 1f / 60f, 2, 59);
            AssertField(schema.Family("self").Field("medicine_count"), 70, 1, FieldTransform.Linear, 0.2f, 4, -1);
            AssertField(schema.Family("ability").Field("weapon_armor_penetration"), 44, 1, FieldTransform.Log1p, 1f, 4, -1);
            AssertField(schema.Family("ability_cell").Field("generators_v4"), 31, 1, FieldTransform.MultiHot, 1f, 4, -1);
            Assert.Equal(new[] { "weapon" }, schema.Family("ability_cell").Field("generators_v4").Labels);

            ActionLayout actions = schema.Actions;
            Assert.Equal(new[] { 37, 80, 117, 8, 125, 64, 637, 32 }, new[]
            {
                actions.AttackOffset, actions.AttackSize, actions.AbilityOffset, actions.AbilitySize,
                actions.AbilityTarget1Offset, actions.AbilityTarget1Size, actions.AbilityTarget2Offset, actions.AbilityTarget2Size,
            });
        }

        [Fact]
        public void ReadsSchemaV4PowerAndV4CePower()
        {
            ObservationSchema vanilla = TestData.Schema("schema_v4_power.json");
            Assert.Equal("rwsim-obs-schema-6", vanilla.Format);
            Assert.Equal(6, vanilla.Version);
            Assert.Equal(new[] { 6620, 139, 893 }, new[] { vanilla.FeatureSize, vanilla.TokenMaskSize, vanilla.ActionMaskSize });
            Assert.Equal("v4", vanilla.Base.Name);
            AssertLayout(vanilla, "structure", 16, 38, 2868, 35);
            AssertField(vanilla.Family("structure").Field("power_role"), 34, 3, FieldTransform.OneHot, 1f, 6, -1);
            Assert.Equal(new[] { "producer", "battery", "transmitter" }, vanilla.Family("structure").Field("power_role").Labels);
            AssertField(vanilla.Family("structure").Field("powered_defenses"), 37, 1, FieldTransform.Log1p, 1f, 6, -1);

            ObservationSchema ce = TestData.Schema("schema_v4_ce_power.json");
            Assert.Equal("rwsim-obs-schema-7", ce.Format);
            Assert.Equal(7, ce.Version);
            Assert.Equal(new[] { 7222, 141, 973 }, new[] { ce.FeatureSize, ce.TokenMaskSize, ce.ActionMaskSize });
            Assert.Equal("v4_ce", ce.Base.Name);
            AssertLayout(ce, "structure", 16, 41, 3262, 37);
            AssertField(ce.Family("structure").Field("power_role"), 37, 3, FieldTransform.OneHot, 1f, 6, -1);
            Assert.Equal(new[] { "producer", "battery", "transmitter" }, ce.Family("structure").Field("power_role").Labels);
            AssertField(ce.Family("structure").Field("powered_defenses"), 40, 1, FieldTransform.Log1p, 1f, 6, -1);
        }

        [Theory]
        [InlineData("schema_v2.json")]
        [InlineData("schema_v4.json")]
        [InlineData("schema_v4_ce.json")]
        [InlineData("schema_v4_power.json")]
        [InlineData("schema_v4_ce_power.json")]
        [InlineData("schema_v4_mount.json")]
        [InlineData("schema_v4_ce_mount.json")]
        [InlineData("schema_v4_gear.json")]
        [InlineData("schema_v4_ce_gear.json")]
        [InlineData("schema_v4_dlc.json")]
        [InlineData("schema_v4_ce_dlc.json")]
        public void BundledLayoutsExposeNativeAttackSummaries(string schemaFile)
        {
            Assert.True(TestData.Schema(schemaFile).SupportsNativeAttacks);
        }

        [Theory]
        [InlineData("their_dps")]
        [InlineData("ready_abilities_count")]
        public void DetailedFieldsCannotReplaceAMissingAttackSummary(string missingField)
        {
            string json = TestData.Text("schema_v4_dlc.json").Replace($"\"{missingField}\"", "\"other_stat\"");
            Assert.False(ObservationSchema.Parse(json, "schema.json").SupportsNativeAttacks);
        }

        [Fact]
        public void ReadsTheCompactFormTheEnvReturns()
        {
            // rwsim_env_schema_json returns the document without whitespace; the golden copies are indented.
            string indented = TestData.Text("schema_v4.json");
            string compact = Compact(indented);

            ObservationSchema schema = ObservationSchema.Parse(compact, "schema.json");

            Assert.DoesNotContain("\n", compact);
            Assert.Equal(6556, schema.FeatureSize);
            Assert.Equal(0.025f, schema.Family("ability").Field("weapon_range").Scale);
        }

        [Fact]
        public void RefusesInvalidJson()
        {
            ModelFormatException error = Assert.Throws<ModelFormatException>(
                () => ObservationSchema.Parse("{\n  \"format\": \"rwsim-obs-schema-2\",\n  \"version\": 2,,\n}", "schema.json"));

            // The second comma, where a member name must follow the first.
            Assert.StartsWith("schema.json: invalid JSON at line 3, column 16:", error.Message);
        }

        [Fact]
        public void RefusesADocumentThatIsNotASchema()
        {
            Assert.Equal("schema.json: $.format: not an observation schema (rwsim-env-config-1)",
                ErrorOf(s => s.Replace("\"rwsim-obs-schema-4\"", "\"rwsim-env-config-1\"")));
        }

        [Fact]
        public void RefusesAMissingMember()
        {
            Assert.Equal("schema.json: $.families[0]: missing member \"max_rows\"",
                ErrorOf(s => ReplaceFirst(s, "\"max_rows\": 1,", "")));
        }

        [Fact]
        public void RefusesAnUnknownTransform()
        {
            Assert.Equal("schema.json: $.families[0].fields[0].transform: unknown transform sqrt",
                ErrorOf(s => ReplaceFirst(s, "\"transform\": \"linear\"", "\"transform\": \"sqrt\"")));
        }

        [Fact]
        public void RefusesFieldsThatLeaveAGap()
        {
            Assert.Equal("schema.json: $.families[0].fields[1]: field pain starts at column 2, not 1 where the previous field ends",
                ErrorOf(s => ReplaceFirst(s, "\"name\": \"pain\",\n          \"offset\": 1,", "\"name\": \"pain\",\n          \"offset\": 2,")));
        }

        [Fact]
        public void RefusesLabelsThatDoNotFillTheField()
        {
            Assert.Equal("schema.json: $.families[0].fields[9]: field stance is 3 wide; its transform needs 2",
                ErrorOf(s => ReplaceFirst(s, "\"mobile\",\n            ", "")));
        }

        [Fact]
        public void RefusesFamiliesThatDisagreeWithTheDeclaredSize()
        {
            Assert.Equal("schema.json: $: the families fill 6556 floats and 139 mask bytes, but the schema declares 6557 and 139",
                ErrorOf(s => ReplaceFirst(s, "\"feature_size\": 6556,", "\"feature_size\": 6557,")));
        }

        [Fact]
        public void RefusesAnAttackHeadThatDoesNotFitItsTargets()
        {
            Assert.Equal("schema.json: $.actions.attack_size: attack_size 81 is not 40 target slots times 2 verb slots",
                ErrorOf(s => ReplaceFirst(s, "\"attack_size\": 80,", "\"attack_size\": 81,")));
        }

        [Fact]
        public void RefusesAPointerIntoAFamilyOfAnotherSize()
        {
            Assert.Equal("schema.json: $.actions.move_family: family enemy has 16 rows, not the 32 the action mask gives it",
                ErrorOf(s => ReplaceFirst(s, "\"move_family\": \"candidate\"", "\"move_family\": \"enemy\"")));
        }

        [Fact]
        public void RefusesADuplicateMember()
        {
            string error = ErrorOf(s => ReplaceFirst(s, "\"version\": 4,", "\"version\": 4,\n  \"version\": 4,"));
            Assert.StartsWith("schema.json: invalid JSON", error);
            Assert.Contains("duplicate", error, System.StringComparison.OrdinalIgnoreCase);
            Assert.Contains("version", error);
        }

        private static string ErrorOf(System.Func<string, string> edit)
        {
            string text = edit(TestData.Text("schema_v4.json"));
            return Assert.Throws<ModelFormatException>(() => ObservationSchema.Parse(text, "schema.json")).Message;
        }

        private static string ReplaceFirst(string text, string oldValue, string newValue)
        {
            int at = text.IndexOf(oldValue, System.StringComparison.Ordinal);
            Assert.True(at >= 0, "test edit not found: " + oldValue);
            return text.Substring(0, at) + newValue + text.Substring(at + oldValue.Length);
        }

        private static string Compact(string json)
        {
            var builder = new System.Text.StringBuilder(json.Length);
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    builder.Append(c);
                    if (c == '\\')
                    {
                        builder.Append(json[++i]);
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                }
                else if (c == '"')
                {
                    inString = true;
                    builder.Append(c);
                }
                else if (c != ' ' && c != '\n' && c != '\r' && c != '\t')
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        }

        private static IEnumerable<string> Describe(IEnumerable<TargetSlotRange> ranges)
        {
            return ranges.Select(r => r.Family + ":" + r.FirstSlot + ":" + r.Rows);
        }

        private static void AssertLayout(ObservationSchema schema, string family, int rows, int width, int featureOffset, int maskOffset)
        {
            SchemaFamily found = schema.Family(family);
            Assert.Equal(new[] { rows, width, featureOffset, maskOffset }, new[] { found.Rows, found.Width, found.FeatureOffset, found.MaskOffset });
        }

        private static void AssertField(SchemaField field, int column, int width, FieldTransform transform, float scale, int since, int baseColumn)
        {
            Assert.Equal(column, field.Column);
            Assert.Equal(width, field.Width);
            Assert.Equal(transform, field.Transform);
            Assert.Equal(scale, field.Scale);
            Assert.Equal(since, field.SinceVersion);
            Assert.Equal(baseColumn, field.BaseColumn);
        }
    }
}

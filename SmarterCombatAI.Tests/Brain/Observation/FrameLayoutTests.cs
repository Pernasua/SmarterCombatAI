using System;
using System.Collections.Generic;
using System.Linq;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class FrameLayoutTests
    {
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
        public void EveryFieldOfEveryRowLandsAtTheSchemasColumns(string file)
        {
            ObservationSchema schema = TestData.Schema(file);
            var buffers = new FrameBuffers(schema);
            var binding = new SchemaBinding(schema);
            float[] expected = new float[schema.FeatureSize];
            byte[] expectedMask = new byte[schema.TokenMaskSize];

            foreach (SchemaFamily family in schema.Families)
            {
                FieldSlot[] slots = BindEvery(binding.Claim(family.Name));
                var rows = new FamilySlots<int>(buffers, family.Name);
                for (int r = 0; r < family.Rows; r++)
                {
                    RowWriter writer = rows.Writer(rows.Add(r));
                    int rowStart = family.FeatureOffset + r * family.Width;
                    expectedMask[family.MaskOffset + r] = 1;
                    for (int f = 0; f < family.Fields.Count; f++)
                    {
                        // A distinct value per row and field, so a value written to the wrong column shows.
                        int seed = 1 + (r * 37 + f) % 11;
                        float[] columns = Write(writer, slots[f], seed);
                        Array.Copy(columns, 0, expected, rowStart + family.Fields[f].Column, columns.Length);
                    }
                }
            }

            binding.Verify();
            Assert.Equal(expected, buffers.Features);
            Assert.Equal(expectedMask, buffers.TokenMask);
            Assert.Equal(schema.ActionMaskSize, buffers.ActionMask.Length);
        }

        [Fact]
        public void SlotsFillRowsFromZeroAndFlagTheTokenMask()
        {
            ObservationSchema schema = TestData.Schema("schema_v2.json");
            var buffers = new FrameBuffers(schema);
            var enemies = new FamilySlots<string>(buffers, "enemy");
            SchemaFamily family = schema.Family("enemy");

            Assert.Equal(0, enemies.Add("a"));
            Assert.Equal(1, enemies.Add("b"));
            Assert.Equal(2, enemies.Count);
            Assert.Equal("b", enemies[1]);
            Assert.True(enemies.Has(1));
            Assert.False(enemies.Has(2));
            Assert.Null(enemies[2]);
            Assert.Equal(new byte[] { 1, 1, 0 }, buffers.TokenMask.Skip(family.MaskOffset).Take(3));
            Assert.Equal(2, buffers.PresentRows(family));
            Assert.Throws<InvalidOperationException>(() => enemies.Writer(2));

            for (int i = 2; i < family.Rows; i++)
            {
                enemies.Add("e" + i);
            }

            Assert.Throws<ObservationException>(() => enemies.Add("one too many"));

            buffers.Clear();
            enemies.Clear();
            Assert.Equal(0, enemies.Count);
            Assert.False(enemies.Has(0));
            Assert.All(buffers.TokenMask, flag => Assert.Equal((byte)0, flag));
        }

        [Fact]
        public void AVerbRowSitsAtItsSlot()
        {
            ObservationSchema schema = TestData.Schema("schema_v2.json");
            var buffers = new FrameBuffers(schema);
            var verbs = new FamilySlots<string>(buffers, "verb");

            verbs.Place(1, "melee verb");

            Assert.False(verbs.Has(0));
            Assert.True(verbs.Has(1));
            Assert.Equal(1, verbs.Count);
            Assert.Equal(new byte[] { 0, 1 }, buffers.TokenMask.Skip(schema.Family("verb").MaskOffset).Take(2));
            Assert.Equal(schema.Family("verb").FeatureOffset + schema.Family("verb").Width, OffsetOf(verbs.Writer(1)));
            Assert.Throws<InvalidOperationException>(() => verbs.Add("primary verb"));
        }

        [Fact]
        public void AFamilyTheSchemaLacksHasNoRows()
        {
            var buffers = new FrameBuffers(TestData.Schema("schema_v2.json"));
            var slots = new FamilySlots<string>(buffers, "squad");

            Assert.Null(slots.Family);
            Assert.Equal(0, slots.Capacity);
            Assert.False(slots.Has(0));
            Assert.Throws<ObservationException>(() => slots.Add("x"));
        }

        [Fact]
        public void BindingRefusesASchemaFieldNoProducerWrites()
        {
            var binding = new SchemaBinding(TestData.Schema("schema_v4.json"));
            FamilyBinding self = binding.Claim("self");
            foreach (SchemaField field in self.Family.Fields)
            {
                if (field.Name != "pain" && field.Name != "hemogen")
                {
                    BindAs(self, field);
                }
            }

            ClaimAllBut(binding, "self");
            var error = Assert.Throws<SchemaBindingException>(() => binding.Verify());
            Assert.Contains("rwsim-obs-schema-4", error.Message);
            Assert.Contains("self.pain (Linear) has no producer", error.Message);
            Assert.Contains("self.hemogen (Linear) has no producer", error.Message);
        }

        [Fact]
        public void BindingRefusesAnotherTransformOrOtherLabels()
        {
            var binding = new SchemaBinding(TestData.Schema("schema_v2.json"));
            FamilyBinding self = binding.Claim("self");
            foreach (SchemaField field in self.Family.Fields)
            {
                if (field.Name == "pain")
                {
                    Assert.False(self.Flag("pain").Present);
                }
                else if (field.Name == "stance")
                {
                    Assert.False(self.OneHot("stance", new[] { "warmup", "mobile", "cooldown" }).Present);
                }
                else
                {
                    BindAs(self, field);
                }
            }

            ClaimAllBut(binding, "self");
            var error = Assert.Throws<SchemaBindingException>(() => binding.Verify());
            Assert.Contains("self.pain is Linear in the schema, but the builder writes Flag", error.Message);
            Assert.Contains("self.stance has labels [mobile, warmup, cooldown] in the schema, but the builder writes [warmup, mobile, cooldown]", error.Message);
        }

        [Fact]
        public void BindingRefusesAnUnclaimedFamilyUnlessTheCallerLeavesItEmpty()
        {
            var binding = new SchemaBinding(TestData.Schema("schema_v2.json"));
            ClaimAllBut(binding, "candidate", "ability", "ability_cell");

            Assert.Equal(new[] { "candidate", "ability", "ability_cell" }, binding.UnclaimedFamilies());
            var error = Assert.Throws<SchemaBindingException>(() => binding.Verify());
            Assert.Contains("family candidate has no producer", error.Message);

            binding.Verify(new[] { "candidate", "ability", "ability_cell" });
        }

        [Fact]
        public void AFamilyOrFieldBoundTwiceIsAProgrammingError()
        {
            var binding = new SchemaBinding(TestData.Schema("schema_v2.json"));
            FamilyBinding self = binding.Claim("self");
            self.Linear("pain");

            Assert.Throws<InvalidOperationException>(() => self.Linear("pain"));
            Assert.Throws<InvalidOperationException>(() => binding.Claim("self"));
        }

        [Fact]
        public void OneProducerBindsV2AndV4()
        {
            // One producer binds v2 and v4 alike: the v4 fields are absent slots on v2.
            foreach (string file in new[] { "schema_v2.json", "schema_v4.json" })
            {
                ObservationSchema schema = TestData.Schema(file);
                FamilyBinding self = new SchemaBinding(schema).Claim("self");
                Assert.Equal(file == "schema_v4.json", self.Linear("hemogen").Present);
                Assert.Equal(file == "schema_v4.json", self.Flag("is_on_fire").Present);
                Assert.True(self.Linear("psyfocus").Present);
            }
        }

        /// <summary>Binds every field of the family by its own transform and labels.</summary>
        internal static FieldSlot[] BindEvery(FamilyBinding family)
        {
            var slots = new FieldSlot[family.Family.Fields.Count];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = BindAs(family, family.Family.Fields[i]);
            }

            return slots;
        }

        private static void ClaimAllBut(SchemaBinding binding, params string[] skipped)
        {
            foreach (SchemaFamily family in binding.Schema.Families)
            {
                if (Array.IndexOf(skipped, family.Name) < 0)
                {
                    BindEvery(binding.Claim(family.Name));
                }
            }
        }

        private static FieldSlot BindAs(FamilyBinding family, SchemaField field)
        {
            switch (field.Transform)
            {
                case FieldTransform.Linear: return family.Linear(field.Name);
                case FieldTransform.Log1p: return family.Log1p(field.Name);
                case FieldTransform.Flag: return family.Flag(field.Name);
                case FieldTransform.Ticks: return family.Ticks(field.Name);
                case FieldTransform.RelPos: return family.RelPos(field.Name);
                case FieldTransform.OneHot: return family.OneHot(field.Name, field.Labels);
                case FieldTransform.MultiHot: return family.MultiHot(field.Name, field.Labels);
                default: throw new ArgumentOutOfRangeException(nameof(field));
            }
        }

        /// <summary>Writes a value of the seed and returns the columns the encoding gives, computed here independently.</summary>
        private static float[] Write(RowWriter writer, FieldSlot slot, int seed)
        {
            float scale = slot.Scale;
            switch (slot.Transform)
            {
                case FieldTransform.Linear:
                    writer.Linear(slot, seed);
                    return new[] { seed * scale };
                case FieldTransform.Log1p:
                    writer.Log1p(slot, seed);
                    return new[] { (float)RowWriter.Log1p((float)(seed * scale)) };
                case FieldTransform.Flag:
                    writer.Flag(slot, seed % 2 == 1);
                    return new[] { seed % 2 == 1 ? 1f : 0f };
                case FieldTransform.Ticks:
                    writer.Ticks(slot, seed * 60);
                    return new[] { (float)RowWriter.Log1p((float)(seed * 60 * scale)), 1f };
                case FieldTransform.OneHot:
                    {
                        int index = seed % slot.Width;
                        writer.OneHot(slot, index);
                        float[] columns = new float[slot.Width];
                        columns[index] = 1f;
                        return columns;
                    }

                case FieldTransform.MultiHot:
                    {
                        uint bits = (uint)seed * 2654435761u;
                        writer.MultiHot(slot, bits);
                        float[] columns = new float[slot.Width];
                        for (int i = 0; i < slot.Width; i++)
                        {
                            columns[i] = ((bits >> i) & 1u) != 0 ? 1f : 0f;
                        }

                        return columns;
                    }

                case FieldTransform.RelPos:
                    {
                        int dx = seed;
                        int dz = -2 * seed;
                        writer.RelPos(slot, dx, dz);
                        float distance = (float)Math.Sqrt(dx * dx + dz * dz);
                        return new[] { dx * scale, dz * scale, (float)RowWriter.Log1p(distance), dx / distance, dz / distance };
                    }

                default:
                    throw new ArgumentOutOfRangeException(nameof(slot));
            }
        }

        private static int OffsetOf(RowWriter writer) => writer.Family.FeatureOffset + writer.Row * writer.Family.Width;
    }
}

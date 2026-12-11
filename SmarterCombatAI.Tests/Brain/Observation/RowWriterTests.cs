using System;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class RowWriterTests
    {
        private static readonly ObservationSchema V2 = TestData.Schema("schema_v2.json");

        [Fact]
        public void LinearMultipliesByTheScale()
        {
            var self = new Row("self");
            FieldSlot health = self.Binding.Linear("summary_health");
            FieldSlot armor = self.Binding.Linear("armor_sharp");

            self.Writer.Linear(health, 0.75f);
            self.Writer.Linear(armor, 1.3f);

            Assert.Equal(0.75f, self.At(health, 0));
            Assert.Equal(1.3f * 0.5f, self.At(armor, 0));
        }

        [Fact]
        public void Log1pClampsAtZeroAsUnitysMaxThenTakesLog1pInDouble()
        {
            var self = new Row("self");
            FieldSlot bleed = self.Binding.Log1p("bleed_rate");
            FieldSlot ticksPerMove = self.Binding.Log1p("ticks_per_move");

            self.Writer.Log1p(bleed, 0.5f);
            Assert.Equal((float)Math.Log(1.5), self.At(bleed, 0));
            self.Writer.Log1p(bleed, -3f);
            Assert.Equal(0f, self.At(bleed, 0));

            // Mathf.Max(NaN, 0) is 0, so the simulator writes log1p(0) for a NaN, never a NaN.
            self.Writer.Log1p(bleed, float.NaN);
            Assert.Equal(0f, self.At(bleed, 0));

            // The product rounds to float before log1p: 13 * (1 / 60f).
            self.Writer.Log1p(ticksPerMove, 13f);
            Assert.Equal((float)RowWriter.Log1p((float)(13f * (1f / 60f))), self.At(ticksPerMove, 0));
        }

        [Fact]
        public void Log1pIsAccurateWhereLogOfOnePlusXIsNot()
        {
            // log(1 + 1e-10) in double is off by about 8e-18; log1p keeps the 5e-21 term.
            Assert.InRange(RowWriter.Log1p(1e-10) - (1e-10 - 5e-21), -1e-26, 1e-26);
            Assert.Equal(Math.Log(2.0), RowWriter.Log1p(1.0), 15);
            Assert.Equal(0.0, RowWriter.Log1p(0.0));
            Assert.Equal(double.PositiveInfinity, RowWriter.Log1p(double.PositiveInfinity));
            Assert.Equal(6.9077552789821368, RowWriter.Log1p(999.0), 13);
        }

        [Fact]
        public void TicksWriteTheLogOfMinutesAndAFlag()
        {
            var self = new Row("self");
            FieldSlot stun = self.Binding.Ticks("stun_ticks_left");

            self.Writer.Ticks(stun, 120);
            Assert.Equal((float)RowWriter.Log1p((float)(120f * (1f / 60f))), self.At(stun, 0));
            Assert.Equal(1f, self.At(stun, 1));

            self.Writer.Ticks(stun, 0);
            Assert.Equal(new[] { 0f, 0f }, new[] { self.At(stun, 0), self.At(stun, 1) });

            self.Writer.Ticks(stun, -7);
            Assert.Equal(new[] { 0f, 0f }, new[] { self.At(stun, 0), self.At(stun, 1) });
        }

        [Fact]
        public void OneHotMarksTheIndexAndMinusOneMarksNothing()
        {
            var self = new Row("self");
            FieldSlot stance = self.Binding.OneHot("stance", new[] { "mobile", "warmup", "cooldown" });

            self.Writer.OneHot(stance, 2);
            Assert.Equal(new[] { 0f, 0f, 1f }, self.Columns(stance));

            self.Writer.OneHot(stance, -1);
            Assert.Equal(new[] { 0f, 0f, 0f }, self.Columns(stance));

            Assert.Throws<ArgumentOutOfRangeException>(() => self.Writer.OneHot(stance, 3));
        }

        [Fact]
        public void MultiHotMarksEachSetBit()
        {
            var candidate = new Row("candidate");
            FieldSlot generators = candidate.Binding.MultiHot("generators", V2.Family("candidate").Field("generators").Labels);

            candidate.Writer.MultiHot(generators, 0b100000000101u);

            float[] expected = new float[12];
            expected[0] = 1f;
            expected[2] = 1f;
            expected[11] = 1f;
            Assert.Equal(expected, candidate.Columns(generators));
        }

        [Fact]
        public void RelPosWritesTheOffsetItsLogDistanceAndDirection()
        {
            var self = new Row("self");
            FieldSlot target = self.Binding.RelPos("intent_target");

            self.Writer.RelPos(target, 3, -4);
            Assert.Equal(new[] { 3f * 0.025f, -4f * 0.025f, (float)RowWriter.Log1p(5.0), 0.6f, -0.8f }, self.Columns(target));

            self.Writer.RelPos(target, 0, 0);
            Assert.Equal(new float[5], self.Columns(target));
        }

        [Fact]
        public void FlagWritesOneOrZero()
        {
            var self = new Row("self");
            FieldSlot drafted = self.Binding.Flag("drafted");

            self.Writer.Flag(drafted, true);
            Assert.Equal(1f, self.At(drafted, 0));
            self.Writer.Flag(drafted, false);
            Assert.Equal(0f, self.At(drafted, 0));
        }

        [Fact]
        public void AValueThatIsNotFiniteThrowsNamingTheField()
        {
            var enemy = new Row("enemy");
            FieldSlot hitChance = enemy.Binding.Linear("my_hit_chance");

            var error = Assert.Throws<ObservationException>(() => enemy.Writer.Linear(hitChance, float.NaN));
            Assert.Contains("enemy.my_hit_chance (row 0)", error.Message);
            Assert.Throws<ObservationException>(() => enemy.Writer.Linear(hitChance, float.PositiveInfinity));
        }

        [Fact]
        public void AFieldTheSchemaLacksIsSkipped()
        {
            var self = new Row("self");
            FieldSlot medicine = self.Binding.Linear("medicine_count");

            Assert.False(medicine.Present);
            self.Writer.Linear(medicine, 3f);
            Assert.All(self.Buffers.Features, value => Assert.Equal(0f, value));
        }

        [Fact]
        public void AWriteInAnotherTransformThanTheBindingThrows()
        {
            var self = new Row("self");
            FieldSlot health = self.Binding.Linear("summary_health");

            Assert.Throws<InvalidOperationException>(() => self.Writer.Flag(health, true));
        }

        [Fact]
        public void RawValuesAreRecordedBesideTheColumnsWhileARecorderIsSet()
        {
            var self = new Row("self", record: true);
            FieldSlot target = self.Binding.RelPos("intent_target");
            FieldSlot stance = self.Binding.OneHot("stance", new[] { "mobile", "warmup", "cooldown" });

            self.Writer.RelPos(target, 3, -4);
            self.Writer.OneHot(stance, 1);

            SchemaFamily family = V2.Family("self");
            Assert.True(self.Buffers.Raw.TryGet(family, 0, target.Index, out double dx, out double dz));
            Assert.Equal(new[] { 3d, -4d }, new[] { dx, dz });
            Assert.True(self.Buffers.Raw.TryGet(family, 0, stance.Index, out double index, out _));
            Assert.Equal(1d, index);
            int pain = 0;
            while (family.Fields[pain].Name != "pain")
            {
                pain++;
            }

            Assert.False(self.Buffers.Raw.TryGet(family, 0, pain, out _, out _));

            self.Buffers.Clear();
            Assert.False(self.Buffers.Raw.TryGet(family, 0, target.Index, out _, out _));
        }

        /// <summary>Row 0 of one family of a v2 frame, with a binding for its fields.</summary>
        private sealed class Row
        {
            public Row(string family, bool record = false)
            {
                Buffers = new FrameBuffers(V2);
                if (record)
                {
                    Buffers.Raw = new RawValues(V2);
                }

                Binding = new SchemaBinding(V2).Claim(family);
                var slots = new FamilySlots<string>(Buffers, family);
                Writer = slots.Writer(slots.Add("subject"));
                Family = V2.Family(family);
            }

            public FrameBuffers Buffers { get; }

            public FamilyBinding Binding { get; }

            public RowWriter Writer { get; }

            public SchemaFamily Family { get; }

            public float At(FieldSlot slot, int column) => Buffers.Features[Family.FeatureOffset + slot.Column + column];

            public float[] Columns(FieldSlot slot)
            {
                float[] values = new float[slot.Width];
                Array.Copy(Buffers.Features, Family.FeatureOffset + slot.Column, values, 0, slot.Width);
                return values;
            }
        }
    }
}

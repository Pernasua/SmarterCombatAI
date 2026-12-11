using System;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// A decision's observation could not be built: a feature that is not finite, or more rows than
    /// a family holds. The simulator throws on the same conditions (observation.cpp RowSink).
    /// </summary>
    public sealed class ObservationException : Exception
    {
        public ObservationException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// Writes one row's fields: each raw value through its field's transform and scale into its
    /// columns, as the simulator's RowSink does (rwsim env/observation.cpp), float for float:
    /// <list type="bullet">
    /// <item>linear: v * scale;</item>
    /// <item>log1p: log1p(max(v, 0) * scale), the product in float and log1p in double;</item>
    /// <item>flag: 1 or 0;</item>
    /// <item>one_hot: 1 in the column of the index, all 0 for -1;</item>
    /// <item>multi_hot: 1 in column i where bit i is set;</item>
    /// <item>ticks: log1p(max(t, 0) * scale), and 1 when t &gt; 0;</item>
    /// <item>rel_pos: dx * scale, dz * scale, log1p(d), dx / d, dz / d with d = sqrt(dx² + dz²) (the last
    /// two 0 at d = 0).</item>
    /// </list>
    /// A write to an absent slot (a field the schema lacks) is skipped. A value that is not finite
    /// throws <see cref="ObservationException"/>. Rows start zeroed, so a row writes only what it has.
    /// </summary>
    public readonly struct RowWriter
    {
        private readonly float[] features;
        private readonly int offset;
        private readonly SchemaFamily family;
        private readonly int row;
        private readonly RawValues raw;

        internal RowWriter(float[] features, SchemaFamily family, int row, RawValues raw)
        {
            this.features = features;
            this.family = family;
            this.row = row;
            this.raw = raw;
            offset = family.FeatureOffset + row * family.Width;
        }

        public SchemaFamily Family => family;

        public int Row => row;

        public void Linear(FieldSlot slot, float value)
        {
            if (!Check(slot, FieldTransform.Linear))
            {
                return;
            }

            Put(slot, 0, value * slot.Scale);
            raw?.Record(family, row, slot.Index, value, 0d);
        }

        public void Log1p(FieldSlot slot, float value)
        {
            if (!Check(slot, FieldTransform.Log1p))
            {
                return;
            }

            Put(slot, 0, Log1pOf(value, slot.Scale));
            raw?.Record(family, row, slot.Index, value, 0d);
        }

        public void Flag(FieldSlot slot, bool value)
        {
            if (!Check(slot, FieldTransform.Flag))
            {
                return;
            }

            Put(slot, 0, value ? 1f : 0f);
            raw?.Record(family, row, slot.Index, value ? 1d : 0d, 0d);
        }

        /// <summary>1 in the column of <paramref name="index"/>; -1 writes all zeros.</summary>
        public void OneHot(FieldSlot slot, int index)
        {
            if (!Check(slot, FieldTransform.OneHot))
            {
                return;
            }

            if (index < -1 || index >= slot.Width)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, family.Name + "." + slot.Name + " has " + slot.Width + " labels");
            }

            for (int i = 0; i < slot.Width; i++)
            {
                Put(slot, i, i == index ? 1f : 0f);
            }

            raw?.Record(family, row, slot.Index, index, 0d);
        }

        public void MultiHot(FieldSlot slot, uint bits)
        {
            if (!Check(slot, FieldTransform.MultiHot))
            {
                return;
            }

            for (int i = 0; i < slot.Width; i++)
            {
                Put(slot, i, ((bits >> i) & 1u) != 0 ? 1f : 0f);
            }

            raw?.Record(family, row, slot.Index, bits, 0d);
        }

        public void Ticks(FieldSlot slot, int ticks)
        {
            if (!Check(slot, FieldTransform.Ticks))
            {
                return;
            }

            Put(slot, 0, Log1pOf(ticks, slot.Scale));
            Put(slot, 1, ticks > 0 ? 1f : 0f);
            raw?.Record(family, row, slot.Index, ticks, 0d);
        }

        /// <summary>An offset (dx, dz) from the deciding pawn's cell.</summary>
        public void RelPos(FieldSlot slot, int dx, int dz)
        {
            if (!Check(slot, FieldTransform.RelPos))
            {
                return;
            }

            float distance = (float)Math.Sqrt((float)(dx * dx + dz * dz));
            Put(slot, 0, (float)dx * slot.Scale);
            Put(slot, 1, (float)dz * slot.Scale);
            Put(slot, 2, Log1pOf(distance, 1f));
            Put(slot, 3, distance > 0f ? (float)dx / distance : 0f);
            Put(slot, 4, distance > 0f ? (float)dz / distance : 0f);
            raw?.Record(family, row, slot.Index, dx, dz);
        }

        /// <summary>
        /// log1p(max(v, 0) * scale) as the simulator computes it: max as Unity's Mathf.Max (a NaN
        /// becomes 0), the product in float, then log1p in double, rounded to float.
        /// </summary>
        public static float Log1pOf(float value, float scale)
        {
            float clamped = value > 0f ? value : 0f;

            // The explicit cast rounds the product to float before log1p, as the simulator's does.
            float product = (float)(clamped * scale);
            return (float)Log1p(product);
        }

        /// <summary>log(1 + x) accurate for small x (Goldberg's method), as C's log1p.</summary>
        public static double Log1p(double x)
        {
            if (double.IsPositiveInfinity(x) || double.IsNaN(x))
            {
                return x;
            }

            double u = 1.0 + x;
            if (u == 1.0)
            {
                return x;
            }

            return Math.Log(u) * (x / (u - 1.0));
        }

        private bool Check(FieldSlot slot, FieldTransform transform)
        {
            if (!slot.Present)
            {
                return false;
            }

            if (slot.Transform != transform)
            {
                throw new InvalidOperationException(family.Name + "." + slot.Name + " is " + slot.Transform + ", written as " + transform);
            }

            return true;
        }

        private void Put(FieldSlot slot, int column, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ObservationException("feature " + family.Name + "." + slot.Name + " (row " + row + ") is not finite: " + value);
            }

            features[offset + slot.Column + column] = value;
        }
    }
}

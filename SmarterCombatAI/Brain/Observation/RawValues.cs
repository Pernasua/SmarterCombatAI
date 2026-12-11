using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The raw values a frame's row writers took, beside the columns they wrote: per family, row and
    /// field, one number (a rel_pos keeps dx and dz; a one-hot its index; a multi-hot its bits; a flag
    /// 1 or 0). Recorded only while a <see cref="FrameBuffers"/> holds one, for review dumps; play
    /// leaves it off, so writing a row allocates nothing.
    /// </summary>
    public sealed class RawValues
    {
        private readonly Dictionary<SchemaFamily, FamilyValues> families = new Dictionary<SchemaFamily, FamilyValues>();

        public RawValues(ObservationSchema schema)
        {
            foreach (SchemaFamily family in schema.Families)
            {
                families.Add(family, new FamilyValues(family.Rows * family.Fields.Count));
            }
        }

        public bool TryGet(SchemaFamily family, int row, int field, out double first, out double second)
        {
            FamilyValues values = families[family];
            int at = row * family.Fields.Count + field;
            first = values.First[at];
            second = values.Second[at];
            return values.Set[at];
        }

        public void Clear()
        {
            foreach (FamilyValues values in families.Values)
            {
                System.Array.Clear(values.Set, 0, values.Set.Length);
            }
        }

        internal void Record(SchemaFamily family, int row, int field, double first, double second)
        {
            FamilyValues values = families[family];
            int at = row * family.Fields.Count + field;
            values.First[at] = first;
            values.Second[at] = second;
            values.Set[at] = true;
        }

        private sealed class FamilyValues
        {
            public FamilyValues(int count)
            {
                First = new double[count];
                Second = new double[count];
                Set = new bool[count];
            }

            public double[] First { get; }

            public double[] Second { get; }

            public bool[] Set { get; }
        }
    }
}

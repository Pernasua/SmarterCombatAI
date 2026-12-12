using System;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// One decision's buffers, laid out by the schema (formats.md, rwsim-obs-schema-2 and later): the
    /// feature buffer (each family's rows back to back), the token mask (1 per present row) and the
    /// action mask. Allocated once per schema and reused: <see cref="Clear"/> zeroes them for the
    /// next decision. Rows fill from row 0 except where a family places a row at its slot (a verb
    /// row); an absent row stays zero and masked, so a family with no rows is masked whole.
    /// </summary>
    public sealed class FrameBuffers
    {
        public FrameBuffers(ObservationSchema schema)
        {
            Schema = schema ?? throw new ArgumentNullException(nameof(schema));
            Features = new float[schema.FeatureSize];
            TokenMask = new byte[schema.TokenMaskSize];
            ActionMask = new byte[schema.ActionMaskSize];
        }

        public ObservationSchema Schema { get; }

        public float[] Features { get; }

        public byte[] TokenMask { get; }

        public byte[] ActionMask { get; }

        /// <summary>Raw values recorded beside the written columns while set (review dumps); null in play.</summary>
        public RawValues Raw { get; set; }

        public void Clear()
        {
            Array.Clear(Features, 0, Features.Length);
            Array.Clear(TokenMask, 0, TokenMask.Length);
            Array.Clear(ActionMask, 0, ActionMask.Length);
            Raw?.Clear();
        }

        internal void CopyFrom(FrameBuffers source)
        {
            Array.Copy(source.Features, Features, Features.Length);
            Array.Copy(source.TokenMask, TokenMask, TokenMask.Length);
            Array.Copy(source.ActionMask, ActionMask, ActionMask.Length);
        }

        public bool IsPresent(SchemaFamily family, int row)
        {
            return row >= 0 && row < family.Rows && TokenMask[family.MaskOffset + row] != 0;
        }

        /// <summary>The number of present rows of the family.</summary>
        public int PresentRows(SchemaFamily family)
        {
            int count = 0;
            for (int row = 0; row < family.Rows; row++)
            {
                count += TokenMask[family.MaskOffset + row];
            }

            return count;
        }

        /// <summary>Marks the row present in the token mask.</summary>
        public void MarkPresent(SchemaFamily family, int row)
        {
            if (row < 0 || row >= family.Rows)
            {
                throw new ObservationException("family " + family.Name + " has " + family.Rows + " rows, not a row " + row);
            }

            TokenMask[family.MaskOffset + row] = 1;
        }

        /// <summary>The writer of a present row.</summary>
        public RowWriter Writer(SchemaFamily family, int row)
        {
            if (!IsPresent(family, row))
            {
                throw new InvalidOperationException("row " + row + " of family " + family.Name + " is not present");
            }

            return new RowWriter(Features, family, row, Raw);
        }
    }
}

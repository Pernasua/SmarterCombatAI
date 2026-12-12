using System;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// A family's slot map: what each row of one decision stands for in the game (a pawn, a thing, a
    /// cell, a usable), tied to the row's token-mask flag. <see cref="Add"/> fills rows from row 0,
    /// as most families do; <see cref="Place"/> puts a row at a fixed index, as a verb row sits at its
    /// verb slot. A family is filled one way or the other. A family the schema lacks has no rows.
    /// Preallocated to the family's row count and reused: <see cref="Clear"/> releases the items.
    /// </summary>
    public sealed class FamilySlots<T>
    {
        private readonly FrameBuffers buffers;
        private readonly T[] items;

        public FamilySlots(FrameBuffers buffers, string family)
        {
            this.buffers = buffers ?? throw new ArgumentNullException(nameof(buffers));
            Name = family;
            buffers.Schema.TryGetFamily(family, out SchemaFamily schemaFamily);
            Family = schemaFamily;
            items = new T[schemaFamily?.Rows ?? 0];
        }

        public string Name { get; }

        /// <summary>The schema's family, or null when the schema lacks it.</summary>
        public SchemaFamily Family { get; }

        public int Capacity => items.Length;

        /// <summary>The rows present.</summary>
        public int Count { get; private set; }

        /// <summary>The row's item; the default for an absent row.</summary>
        public T this[int row] => Has(row) ? items[row] : default(T);

        public bool Has(int row) => row >= 0 && row < items.Length && buffers.IsPresent(Family, row);

        /// <summary>Adds the next row (row <see cref="Count"/>), marks it present and returns its index.</summary>
        public int Add(T item)
        {
            int row = Count;
            if (row >= items.Length)
            {
                throw new ObservationException("family " + Name + " holds " + items.Length + " rows");
            }

            if (buffers.IsPresent(Family, row))
            {
                throw new InvalidOperationException("family " + Name + " mixes placed and added rows");
            }

            items[row] = item;
            buffers.MarkPresent(Family, row);
            Count = row + 1;
            return row;
        }

        /// <summary>Puts a row at a fixed index and marks it present.</summary>
        public void Place(int row, T item)
        {
            if (row < 0 || row >= items.Length)
            {
                throw new ObservationException("family " + Name + " has " + items.Length + " rows, not a row " + row);
            }

            if (!buffers.IsPresent(Family, row))
            {
                buffers.MarkPresent(Family, row);
                Count++;
            }

            items[row] = item;
        }

        /// <summary>The writer of a present row.</summary>
        public RowWriter Writer(int row) => buffers.Writer(Family, row);

        /// <summary>Forgets every row's item; <see cref="FrameBuffers.Clear"/> clears the mask flags.</summary>
        public void Clear()
        {
            Array.Clear(items, 0, items.Length);
            Count = 0;
        }

        internal void CopyFrom(FamilySlots<T> source)
        {
            Array.Copy(source.items, items, items.Length);
            Count = source.Count;
        }
    }
}

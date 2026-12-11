namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// A producer's handle on one schema field (<see cref="FamilyBinding"/>): its columns in the row,
    /// its transform and scale. A field the schema lacks gives an absent slot, and writes to it are
    /// skipped, so one producer serves every schema (v2 has no v4 field).
    /// </summary>
    public readonly struct FieldSlot
    {
        internal FieldSlot(SchemaField field, int index)
        {
            Field = field;
            Index = index;
            Column = field.Column;
            Width = field.Width;
            Scale = field.Scale;
            Transform = field.Transform;
        }

        /// <summary>The schema's field, or null when the schema lacks it.</summary>
        public SchemaField Field { get; }

        /// <summary>The field's index in its family's field list.</summary>
        public int Index { get; }

        /// <summary>The field's first column within its family's row.</summary>
        public int Column { get; }

        public int Width { get; }

        public float Scale { get; }

        public FieldTransform Transform { get; }

        public bool Present => Field != null;

        public string Name => Field?.Name;
    }
}

using System;
using System.Collections.Generic;
using System.Text;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// A schema the builder cannot produce: a field of a family no producer writes, a family no
    /// producer claims, or a field whose transform or labels differ from what its producer encodes.
    /// Raised when a schema is loaded, so a model never runs on columns left at zero.
    /// </summary>
    public sealed class SchemaBindingException : Exception
    {
        public SchemaBindingException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// The producers' claim on a schema's fields. Each family producer claims its family and binds
    /// every field it writes by name and transform, receiving a <see cref="FieldSlot"/>; then
    /// <see cref="Verify"/> refuses the schema when any field of a family with rows is left
    /// unbound, or any family with rows is unclaimed, unless the caller lists that family as one
    /// it leaves empty.
    /// </summary>
    public sealed class SchemaBinding
    {
        private readonly Dictionary<string, FamilyBinding> claimed = new Dictionary<string, FamilyBinding>(StringComparer.Ordinal);
        private readonly List<string> problems = new List<string>();

        public SchemaBinding(ObservationSchema schema)
        {
            Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        }

        public ObservationSchema Schema { get; }

        /// <summary>
        /// Starts a producer's binding of a family. A family the schema lacks gives a binding whose
        /// slots are all absent. Throws when another producer already claimed it.
        /// </summary>
        public FamilyBinding Claim(string family)
        {
            if (claimed.ContainsKey(family))
            {
                throw new InvalidOperationException("family " + family + " is claimed twice");
            }

            Schema.TryGetFamily(family, out SchemaFamily schemaFamily);
            var binding = new FamilyBinding(this, family, schemaFamily);
            claimed.Add(family, binding);
            return binding;
        }

        /// <summary>The families with rows in the schema that no producer claimed, in schema order.</summary>
        public List<string> UnclaimedFamilies()
        {
            var unclaimed = new List<string>();
            foreach (SchemaFamily family in Schema.Families)
            {
                if (family.Rows > 0 && !claimed.ContainsKey(family.Name))
                {
                    unclaimed.Add(family.Name);
                }
            }

            return unclaimed;
        }

        /// <summary>
        /// Throws <see cref="SchemaBindingException"/> naming every problem: a binding whose transform
        /// or labels differ from the schema's, a field of a claimed family no producer bound, and a
        /// family with rows no producer claimed that <paramref name="leftEmpty"/> does not name.
        /// </summary>
        public void Verify(ICollection<string> leftEmpty = null)
        {
            var all = new List<string>(problems);
            foreach (SchemaFamily family in Schema.Families)
            {
                if (family.Rows == 0)
                {
                    continue;
                }

                if (!claimed.TryGetValue(family.Name, out FamilyBinding binding))
                {
                    if (leftEmpty == null || !leftEmpty.Contains(family.Name))
                    {
                        all.Add("family " + family.Name + " has no producer");
                    }

                    continue;
                }

                foreach (SchemaField field in family.Fields)
                {
                    if (!binding.IsBound(field.Name))
                    {
                        all.Add("field " + family.Name + "." + field.Name + " (" + field.Transform + ") has no producer");
                    }
                }
            }

            if (all.Count > 0)
            {
                var message = new StringBuilder(Schema.Format + ": the observation builder cannot produce this schema:");
                foreach (string problem in all)
                {
                    message.Append("\n  ").Append(problem);
                }

                throw new SchemaBindingException(message.ToString());
            }
        }

        internal void Problem(string problem)
        {
            problems.Add(problem);
        }
    }

    /// <summary>One producer's binding of one family (<see cref="SchemaBinding.Claim"/>).</summary>
    public sealed class FamilyBinding
    {
        private readonly SchemaBinding owner;
        private readonly HashSet<string> bound = new HashSet<string>(StringComparer.Ordinal);

        internal FamilyBinding(SchemaBinding owner, string name, SchemaFamily family)
        {
            this.owner = owner;
            Name = name;
            Family = family;
        }

        public string Name { get; }

        /// <summary>The schema's family, or null when the schema lacks it.</summary>
        public SchemaFamily Family { get; }

        public FieldSlot Linear(string field) => Bind(field, FieldTransform.Linear, null);

        public FieldSlot Log1p(string field) => Bind(field, FieldTransform.Log1p, null);

        public FieldSlot Flag(string field) => Bind(field, FieldTransform.Flag, null);

        public FieldSlot Ticks(string field) => Bind(field, FieldTransform.Ticks, null);

        public FieldSlot RelPos(string field) => Bind(field, FieldTransform.RelPos, null);

        /// <summary>A one-hot field whose index counts in <paramref name="labels"/>, which must equal the schema's labels.</summary>
        public FieldSlot OneHot(string field, IReadOnlyList<string> labels) => Bind(field, FieldTransform.OneHot, labels);

        /// <summary>A multi-hot field whose bit i is <paramref name="labels"/>[i], which must equal the schema's labels.</summary>
        public FieldSlot MultiHot(string field, IReadOnlyList<string> labels) => Bind(field, FieldTransform.MultiHot, labels);

        internal bool IsBound(string field) => bound.Contains(field);

        private FieldSlot Bind(string field, FieldTransform transform, IReadOnlyList<string> labels)
        {
            if (!bound.Add(field))
            {
                throw new InvalidOperationException("field " + Name + "." + field + " is bound twice");
            }

            if (Family == null || !Family.TryGetField(field, out SchemaField schemaField))
            {
                return default(FieldSlot);
            }

            if (schemaField.Transform != transform)
            {
                owner.Problem("field " + Name + "." + field + " is " + schemaField.Transform + " in the schema, but the builder writes "
                    + transform);
                return default(FieldSlot);
            }

            if (labels != null && !SameLabels(labels, schemaField.Labels))
            {
                owner.Problem("field " + Name + "." + field + " has labels [" + string.Join(", ", schemaField.Labels)
                    + "] in the schema, but the builder writes [" + string.Join(", ", labels) + "]");
                return default(FieldSlot);
            }

            int index = 0;
            while (!ReferenceEquals(Family.Fields[index], schemaField))
            {
                index++;
            }

            return new FieldSlot(schemaField, index);
        }

        private static bool SameLabels(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

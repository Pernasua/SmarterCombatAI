using System;
using System.Collections.Generic;
using System.IO;
using SmarterCombatAI.Brain.Observation;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>The kinds of defs the coverage list names.</summary>
    public enum CoverageKind : byte
    {
        /// <summary>Humanlike and combat mechanoid race ThingDefs the simulator fields as controlled pawns.</summary>
        Race,

        /// <summary>Organic animal race ThingDefs the simulator supports as hostile/manhunter combatants.</summary>
        ManhunterRace,

        /// <summary>Every ThingDef of the simulator's pack: weapons, apparel, drugs, medicine, buildings.</summary>
        Thing,

        Hediff,
        Ability,
        Gene,

        /// <summary>
        /// Abilities the brain can use in schemas v2 and v3_ce: the simulator runs the whole cast and
        /// the ability has an effect those schemas show (rwsim env::ability_covered, the base set).
        /// </summary>
        CoveredAbility,

        /// <summary>Abilities the brain can use in schemas v4 and v4_ce (the v4 set: Coagulate joins).</summary>
        CoveredAbilityV4,
    }

    /// <summary>
    /// The simulator's training data and supported actions. The race and ability lists determine
    /// which pawns and casts the model supports. Item names are training metadata only.
    /// </summary>
    /// <remarks>
    /// Text format: '#' comment lines, '@key value' metadata lines, '[races]', '[things]',
    /// '[hediffs]', '[abilities]', '[genes]', '[covered_abilities]' and '[covered_abilities_v4]'
    /// section lines, and one defName per line.
    /// </remarks>
    public sealed class CoverageList
    {
        private readonly HashSet<string>[] sets;
        private readonly Dictionary<string, string> meta = new Dictionary<string, string>();

        private CoverageList()
        {
            sets = new HashSet<string>[8];
            for (int i = 0; i < sets.Length; i++)
            {
                sets[i] = new HashSet<string>(StringComparer.Ordinal);
            }
        }

        /// <summary>The list's logical name as an embedded resource of the mod's assembly.</summary>
        public const string ResourceName = "SmarterCombatAI.Resources.rwsim-coverage.txt";

        public const string CombatExtendedResourceName = "SmarterCombatAI.Resources.rwsim-coverage-ce.txt";

        private static CoverageList embedded;
        private static CoverageList ceEmbedded;

        /// <summary>The list embedded in this assembly, read once and shared.</summary>
        public static CoverageList Embedded => embedded ?? (embedded = LoadEmbedded(typeof(CoverageList).Assembly));

        public static CoverageList CombatExtended => ceEmbedded
            ?? (ceEmbedded = LoadEmbedded(typeof(CoverageList).Assembly, CombatExtendedResourceName));

        /// <summary>Reads the list embedded in the assembly under <see cref="ResourceName"/>.</summary>
        public static CoverageList LoadEmbedded(System.Reflection.Assembly assembly, string resource = ResourceName)
        {
            using (Stream stream = assembly.GetManifestResourceStream(resource))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(assembly.GetName().Name + " embeds no " + resource);
                }

                using (var reader = new StreamReader(stream))
                {
                    return Parse(reader);
                }
            }
        }

        public static CoverageList Parse(TextReader reader)
        {
            var list = new CoverageList();
            HashSet<string> current = null;
            int lineNumber = 0;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                line = line.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (line[0] == '@')
                {
                    int space = line.IndexOf(' ');
                    string key = space < 0 ? line.Substring(1) : line.Substring(1, space - 1);
                    list.meta[key] = space < 0 ? "" : line.Substring(space + 1).Trim();
                    continue;
                }

                if (line[0] == '[')
                {
                    current = list.sets[(int)SectionKind(line, lineNumber)];
                    continue;
                }

                if (current == null)
                {
                    throw new FormatException("coverage list line " + lineNumber + ": a def name before any section");
                }

                current.Add(line);
            }

            return list;
        }

        public bool Has(CoverageKind kind, string defName) => defName != null && sets[(int)kind].Contains(defName);

        internal bool SupportsAbility(string name, UsableSet set)
        {
            CoverageKind kind = set == UsableSet.V4 ? CoverageKind.CoveredAbilityV4 : CoverageKind.CoveredAbility;
            return Has(kind, name);
        }

        // A native attack can be visible to the model without being a cast it can order.
        internal bool MissingAttack(string name, UsableSet set, bool hostile, bool aiCanUse, bool observable) =>
            hostile && aiCanUse && !observable && !SupportsAbility(name, set);

        public int Count(CoverageKind kind) => sets[(int)kind].Count;

        /// <summary>A metadata value ('@key value'), or "" when the list has none.</summary>
        public string Meta(string key) => meta.TryGetValue(key, out string value) ? value : "";

        private static CoverageKind SectionKind(string line, int lineNumber)
        {
            switch (line)
            {
                case "[races]": return CoverageKind.Race;
                case "[manhunter_races]": return CoverageKind.ManhunterRace;
                case "[things]": return CoverageKind.Thing;
                case "[hediffs]": return CoverageKind.Hediff;
                case "[abilities]": return CoverageKind.Ability;
                case "[genes]": return CoverageKind.Gene;
                case "[covered_abilities]": return CoverageKind.CoveredAbility;
                case "[covered_abilities_v4]": return CoverageKind.CoveredAbilityV4;
                default: throw new FormatException("coverage list line " + lineNumber + ": unknown section " + line);
            }
        }
    }
}

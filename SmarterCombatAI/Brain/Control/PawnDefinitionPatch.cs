using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace SmarterCombatAI.Brain.Control
{
    internal static class PawnDefinitionPatch
    {
        // RimWorld applies patches before it resolves ParentName. A race can match the
        // selector and also inherit from a matching ancestor later in the file.
        public static bool Apply(XmlDocument defs, string xpath, XmlNode value)
        {
            var pending = new Queue<XmlElement>(defs.SelectNodes(xpath).Cast<XmlElement>());
            var children = defs.SelectNodes("Defs/*[@ParentName]").Cast<XmlElement>()
                .ToLookup(def => def.GetAttribute("ParentName"));
            var races = new HashSet<XmlElement>();
            var inherited = new HashSet<XmlElement>();
            while (pending.TryDequeue(out XmlElement race))
            {
                if (!races.Add(race) || !race.HasAttribute("Name"))
                    continue;

                foreach (XmlElement child in children[race.GetAttribute("Name")])
                {
                    if (ReplacesParent(child))
                        continue;

                    inherited.Add(child);
                    pending.Enqueue(child);
                }
            }

            foreach (XmlElement template in value.ChildNodes.OfType<XmlElement>())
            {
                foreach (XmlElement race in races)
                    RegisterOnce(race, template, inherited.Contains(race));
            }

            return races.Count > 0;
        }

        private static bool ReplacesParent(XmlElement node) =>
            string.Equals(node?.GetAttribute("Inherit"), "false", StringComparison.OrdinalIgnoreCase);

        private static void RegisterOnce(XmlElement race, XmlElement template, bool inheritsRace)
        {
            XmlElement list = race[template.Name];
            if (list == null)
            {
                if (!inheritsRace)
                    race.AppendChild(race.OwnerDocument.ImportNode(template, true));
                return;
            }

            // RimWorld appends child entries. Keep the first local registration only
            // when the parent won't supply one, preserving the order of other mods' entries.
            bool registered = inheritsRace && !ReplacesParent(list);
            XmlElement item = template["li"];
            string className = item.GetAttribute("Class");
            foreach (XmlElement entry in list.ChildNodes.OfType<XmlElement>().ToArray())
            {
                bool matches = className.Length > 0
                    ? entry.GetAttribute("Class") == className
                    : entry.InnerText.Trim() == item.InnerText;
                if (entry.Name != "li" || !matches)
                    continue;

                if (registered)
                    list.RemoveChild(entry);
                registered = true;
            }

            if (!registered)
                list.AppendChild(race.OwnerDocument.ImportNode(item, true));
        }
    }
}

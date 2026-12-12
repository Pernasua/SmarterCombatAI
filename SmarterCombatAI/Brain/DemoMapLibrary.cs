using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SmarterCombatAI.Brain
{
    /// <summary>Local simulator files live outside the mod so an update cannot overwrite or publish them.</summary>
    internal static class DemoMapLibrary
    {
        internal sealed record Entry(string Key, string Title, DemoMapBlueprint Blueprint);

        internal static IReadOnlyList<Entry> Read(string directory, Action<string> report)
        {
            var entries = new List<Entry>();
            if (!Directory.Exists(directory))
                return entries;

            var keys = new HashSet<string>(DemoMapBlueprint.ListEmbeddedNames(), StringComparer.OrdinalIgnoreCase);
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            string[] files;
            try
            {
                files = Directory.GetFiles(directory, "*.json", options);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                report(e.Message);
                return entries;
            }

            Array.Sort(files, StringComparer.Ordinal);
            foreach (string path in files)
            {
                string key = Path.GetFileNameWithoutExtension(path);
                if (key.Equals("MANIFEST", StringComparison.OrdinalIgnoreCase) || keys.Contains(key))
                    continue;
                try
                {
                    using var stream = File.OpenRead(path);
                    DemoMapBlueprint blueprint = DemoMapBlueprint.Read(stream, path);
                    string title = blueprint.Name.Replace('_', ' ');
                    if (title == title.ToLowerInvariant())
                        title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(title);
                    entries.Add(new Entry(key, title, blueprint));
                    keys.Add(key);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModelFormatException)
                {
                    report(e.Message);
                }
            }

            // Different ship variants can share a display name. Keep their on-disk identities for saved choices.
            var repeated = entries.GroupBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return entries.Select(e => repeated.Contains(e.Title) ? e with { Title = e.Title + " (" + e.Key + ")" } : e)
                .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
}

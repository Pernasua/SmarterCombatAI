using System;
using System.IO;
using SmarterCombatAI.Brain;

namespace SmarterCombatAI.Tests.Brain
{
    /// <summary>The test project's Data folder and scratch folders.</summary>
    internal static class TestData
    {
        public static string PathOf(string name)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", name);
        }

        public static string Text(string name)
        {
            return File.ReadAllText(PathOf(name));
        }

        public static ObservationSchema Schema(string name)
        {
            return ObservationSchema.ReadFile(PathOf(name));
        }

        /// <summary>A new empty folder under the temp directory; the caller deletes it.</summary>
        public static string NewFolder()
        {
            string path = Path.Combine(Path.GetTempPath(), "sca-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}

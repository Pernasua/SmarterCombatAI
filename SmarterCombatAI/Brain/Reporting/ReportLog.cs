using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SmarterCombatAI.Brain.Reporting
{
    internal static class ReportLog
    {
        private static readonly Regex LongNumber = new Regex(@"[0-9]{10}");
        private static readonly Regex ExceptionType = new Regex(@"\b[A-Za-z_][A-Za-z0-9_.]*Exception\b", RegexOptions.NonBacktracking);
        private static readonly Regex Method = new Regex(@"^[A-Za-z_][A-Za-z0-9_.+]*[.:][A-Za-z_][A-Za-z0-9_]*\z");

        internal static string Identifier(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 96 || LongNumber.IsMatch(value))
                return null;
            foreach (char c in value)
                if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '.' && c != '-' && c != '+')
                    return null;
            return value;
        }

        // Extract known fields instead of trying to redact arbitrary messages from other mods.
        internal static string Summarize(string message, string stack)
        {
            stack ??= string.Empty;
            bool ours = message.Contains("SmarterCombatAI") || message.StartsWith("[SCA]", StringComparison.Ordinal)
                || stack.Contains("SmarterCombatAI");
            if (!ours && !message.Contains("Exception"))
                return null;

            var lines = new List<string>();
            string type = Identifier(ExceptionType.Match(message).Value);
            if (type != null)
                lines.Add(type);
            else if (!ours)
                return null;
            else
                lines.Add("SmarterCombatAI");

            AddFrames(message, lines);
            AddFrames(stack, lines);
            return string.Join("\n    ", lines);
        }

        private static void AddFrames(string text, List<string> lines)
        {
            foreach (var raw in text.AsSpan().EnumerateLines())
            {
                if (lines.Count >= 9)
                    return;
                var line = raw.TrimStart();
                if (line.StartsWith("at "))
                    line = line.Slice(3);
                int args = line.IndexOf('(');
                if (args <= 0 || args > 140)
                    continue;
                string method = line.Slice(0, args).TrimEnd().ToString();
                if (Method.IsMatch(method) && !LongNumber.IsMatch(method) && !lines.Contains(method))
                    lines.Add(method);
            }
        }
    }
}

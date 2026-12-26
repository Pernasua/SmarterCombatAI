using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using SmarterCombatAI.Brain.Reporting;
using SmarterCombatAI.Control;
using SmarterCombatAI.Demos;
using Steamworks;
using Verse;
using Verse.Steam;

namespace SmarterCombatAI.Settings
{
    // Read game state on the UI thread before handing the text to the uploader.
    internal static class CombatReport
    {
        internal static string Capture()
        {
            var report = new StringBuilder();
            report.AppendLine($"RimWorld {VersionControl.CurrentVersionStringWithRev}");
            report.AppendLine($"Smarter Combat AI {SmarterCombatAIMod.BuildId}");
            if (SteamManager.Initialized)
                report.AppendLine($"Steam ID (reported) {SteamUser.GetSteamID().m_SteamID}");
            report.AppendLine($"Combat Extended listed={CeDetector.Listed}, integration={CeDetector.CodeLoaded}");
            var model = ModelHost.Model?.Manifest;
            if (model == null)
                report.AppendLine("No model loaded");
            else
                report.AppendLine($"Model {model.Ruleset} {model.ReleaseVersion}, schema {model.Schema.Version}, alternate={ModelHost.StoodIn}");

            var match = DemoMatch.Active;
            AddSettings(report, match?.CombatSettings ?? SmarterCombatAIMod.Settings);
            if (Current.Game != null)
                AddCombat(report, match);

            AddLog(report);
            report.AppendLine().AppendLine("Load order");
            foreach (var mod in LoadedModManager.RunningModsListForReading)
            {
                string package = ReportLog.Identifier(mod.PackageIdPlayerFacing);
                string version = ReportLog.Identifier(mod.ModMetaData?.ModVersion);
                if (package == null)
                    continue;
                report.AppendLine(version == null ? package : $"{package} {version}");
            }
            return report.ToString();
        }

        private static void AddSettings(StringBuilder report, BrainSettings s)
        {
            report.AppendLine($"Brain={s.Enabled}, raiders={s.SeatRaiders}, allies={s.SeatAllies}, mechs={s.SeatMechanoids}");
            report.AppendLine($"Colonists={s.SeatColonists}, auto equip={s.ColonistsAutoEquip}, allow uncovered allies={s.AllowUncoveredAllies}");
            report.AppendLine($"Enemy tier={s.EnemyTier}, friendly tier={s.PlayerSideTier}, scale by skill={s.ScaleHumanSkillWithStats}");
            report.AppendLine($"Decision floor={s.DecisionFloorTicks}, memory={s.EngagementMemoryTicks}, record replays={s.RecordCombatReplays}");
        }

        private static void AddCombat(StringBuilder report, DemoMatch match)
        {
            report.AppendLine().AppendLine($"Tick {Find.TickManager.TicksGame}, difficulty={ReportLog.Identifier(Find.Storyteller?.difficultyDef?.defName)}");
            var director = Current.Game.GetComponent<BrainDirector>();
            if (director != null)
            {
                var pawns = director.ControlledPawns;
                var meter = director.Meter.Read();
                report.AppendLine($"Decision source active={director.Source != null}, {meter.Decisions} decisions in {meter.TicksMeasured} ticks");
                report.AppendLine($"Controlled={pawns.Count}, pending={pawns.Count(p => p.InFlight)}, failed orders={pawns.Count(p => p.IntentFailed)}");
                foreach (var group in pawns.GroupBy(p => p.Intent.Kind))
                    report.AppendLine($"  {group.Key} x{group.Count()}");
            }

            if (match == null)
                return;
            var options = match.Options;
            var scene = match.Scene;
            string id = scene.category == DemoCategory.Imported ? "Imported" : ReportLog.Identifier(scene.defName);
            report.AppendLine($"Demo {id}, elapsed={match.ElapsedTicks}, seed={options.Seed}, size={options.SquadSize}, tier={options.Tier}");
            AddSide(report, $"Attackers ({options.Attackers})", match.Attackers);
            AddSide(report, $"Defenders ({options.Defenders})", match.Defenders);
        }

        private static void AddSide(StringBuilder report, string side, IReadOnlyList<Pawn> pawns)
        {
            var active = pawns.Where(p => p.Spawned && !p.Downed && !p.Dead).ToArray();
            report.AppendLine($"{side} active={active.Length}/{pawns.Count}, moving={active.Count(p => p.pather?.Moving == true)}");
            foreach (var group in active.GroupBy(p => ReportLog.Identifier(p.CurJob?.def?.defName) ?? "No job"))
                report.AppendLine($"  {group.Key} x{group.Count()}");
        }

        private static void AddLog(StringBuilder report)
        {
            report.AppendLine().AppendLine("Recent combat warnings and exceptions (newest first)");
            int count = 0;
            int gaps = 0;
            foreach (var entry in Log.Messages.Reverse())
            {
                if (string.IsNullOrEmpty(entry.text))
                    continue;
                if (entry.type == LogMessageType.Message)
                {
                    if (entry.text.StartsWith("[SmarterCombatAI]") && entry.text.Contains("returns to vanilla AI"))
                        gaps += entry.repeats;
                    continue;
                }
                if (count >= 12)
                    continue;

                string summary = ReportLog.Summarize(entry.text, entry.StackTrace);
                if (summary == null)
                    continue;
                report.AppendLine($"{entry.type} x{entry.repeats} {summary}");
                count++;
            }
            if (count == 0)
                report.AppendLine("None");
            report.AppendLine($"Coverage handoffs in log={gaps}");
        }
    }
}

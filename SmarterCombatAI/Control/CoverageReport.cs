using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LudeonTK;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using Verse;

namespace SmarterCombatAI.Control
{
    internal static class CoverageReport
    {
        [DebugAction("Smarter Combat AI", "Coverage report", allowedGameStates = AllowedGameStates.Playing)]
        private static void LogReport() => Log.Message(Build());

        internal static string Build()
        {
            var text = new StringBuilder();
            text.AppendLine("Smarter Combat AI coverage report");
            text.AppendLine($"Simulator pack: game {Coverage.List.Meta("game_version")}, source hash {Coverage.List.Meta("source_hash")}");
            var races = DefDatabase<ThingDef>.AllDefs.Where(d => d.category == ThingCategory.Pawn && d.race != null);
            Section(text, "Humanlike races", races.Where(d => d.race.Humanlike), Coverage.SupportsRace);
            Section(text, "Mechanoid races", races.Where(d => d.race.IsMechanoid), Coverage.SupportsRace);
            Section(text, "Animals", races.Where(d => d.race.Animal), Coverage.CoveredAnimalRace);
            text.AppendLine("Gear and passive effects use live stats. Skipped actions alone do not disable an eligible pawn.");

            Map map = Find.CurrentMap;
            if (map == null)
                return text.ToString();

            var pawns = map.mapPawns.AllPawnsSpawned;
            var combatants = pawns.Where(p => Coverage.TrackedRace(p.def)).ToList();
            var set = ModelHost.Source?.UsableSet ?? UsableSet.V4;
            text.AppendLine("Individual control:");
            foreach (Pawn pawn in combatants)
            {
                if (Coverage.NativeRole(pawn))
                    text.AppendLine($"  {pawn.LabelShort} #{pawn.thingIDNumber}: native jobs");
                else if ((Coverage.ControlGap(pawn) ?? Coverage.HookGap(pawn)) is { } gap)
                    text.AppendLine($"  {gap.Diagnostic}");
                else
                    text.AppendLine($"  {pawn.LabelShort} #{pawn.thingIDNumber} ({ControlTable.SeatOf(pawn)}): compatible");
                if (pawn.abilities == null)
                    continue;

                foreach (Ability ability in pawn.abilities.AllAbilitiesForReading)
                {
                    if (!Usables.IsCovered(ability.def, set))
                        text.AppendLine($"    Action unavailable to the model: {ability.def.defName} ({ability.def.modContentPack?.Name})");
                }
            }

            int tick = Find.TickManager.TicksGame;
            var settings = BrainControl.Settings;
            var combat = map.GetComponent<CombatMap>();
            int memory = settings.EngagementMemoryTicks;
            var native = pawns.Where(Coverage.CheckAttacks).ToList();
            text.AppendLine("Side handoffs:");
            foreach (Faction side in combatants.Select(p => p.Faction).Where(f => f != null).Distinct())
            {
                var enemies = new List<string>();
                var allies = new List<string>();
                foreach (Pawn other in native)
                {
                    if (Coverage.EnemyGap(other, side, tick, memory) is { } enemy)
                        enemies.Add(enemy.Diagnostic);
                    if (Coverage.AllyGap(other, side, tick, memory) is { } ally)
                        allies.Add(ally.Diagnostic);
                }

                // During a leap the attacker is in a flyer, outside the spawned pawn list.
                if (combat.FindFightGap(side, tick, settings) is { } flying && !flying.Pawn.Spawned)
                {
                    if (Coverage.OwnSide(flying.Pawn, side))
                        allies.Add(flying.Diagnostic);
                    else
                        enemies.Add(flying.Diagnostic);
                }

                string allyStatus = settings.AllowUncoveredAllies ? "ignored by settings" : "uncovered";
                text.AppendLine($"  {side.Name}: enemies {Describe(enemies, "uncovered")}; allies fighting {Describe(allies, allyStatus)}");
            }
            return text.ToString();
        }

        private static string Describe(List<string> reasons, string status) =>
            reasons.Count == 0 ? "covered" : $"{status}, {string.Join(", ", reasons)}";

        private static void Section(StringBuilder text, string title, IEnumerable<ThingDef> races, Func<ThingDef, bool> covered)
        {
            List<ThingDef> all = races.ToList();
            List<string> outside = all.Where(d => !covered(d)).Select(d => d.defName).OrderBy(n => n).ToList();
            text.AppendLine($"{title}: {all.Count - outside.Count} supported by race, {outside.Count} checked individually in combat");
            if (outside.Count > 0)
                text.AppendLine(string.Join(", ", outside));
        }
    }
}

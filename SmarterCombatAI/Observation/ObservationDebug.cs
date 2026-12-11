using System;
using System.Collections.Generic;
using System.IO;
using LudeonTK;
using RimWorld;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The observation's debug tools: a dump of one frame with each row's game subject, and the debug
    /// action that builds the selected pawn's observation in the loaded model's schema and writes it to
    /// the profile's Config folder (SmarterCombatAI/observations).
    /// </summary>
    public static class ObservationDebug
    {
        /// <summary>The frame as sca-observation-dump-1 JSON with its builder's context in the header.</summary>
        public static string Dump(ObservationBuilder builder)
        {
            ObservationFrame frame = builder.Frame;
            Pawn pawn = frame.Pawn;
            var header = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("game_version", VersionControl.CurrentVersionStringWithRev),
                new KeyValuePair<string, string>("tick", frame.Tick.ToString()),
                new KeyValuePair<string, string>("pawn", Describe(pawn)),
                new KeyValuePair<string, string>("role", builder.Context.Role.ToString()),
                new KeyValuePair<string, string>("fight_elapsed_ticks", (builder.Context.Fight?.ElapsedTicks ?? 0).ToString()),
                new KeyValuePair<string, string>("map_size", pawn.MapHeld.Size.ToString()),
            };
            return ObservationDump.Write(frame.Buffers, header, (family, row) => Subject(frame, family, row));
        }

        /// <summary>What a row stands for: a thing's id, def, cell and faction, or a cell.</summary>
        public static string Subject(ObservationFrame frame, SchemaFamily family, int row)
        {
            switch (family.Name)
            {
                case "self":
                case "context":
                    return Describe(frame.Pawn);
                case "verb":
                    Verb verb = frame.Verbs[row];
                    return verb == null ? null : (verb.EquipmentSource?.def.defName ?? "body") + " " + verb.GetType().Name;
                case "teammate":
                    return Describe(frame.Teammates[row]);
                case "enemy":
                    return Describe(frame.Enemies[row]);
                case "structure":
                    return Describe(frame.Structures[row]);
                case "hazard":
                    LocalTargetInfo hazard = frame.Hazards[row];
                    return hazard.HasThing ? Describe(hazard.Thing) : "cell " + hazard.Cell;
                case "cell_target":
                    return "cell " + frame.CellTargets[row];
                case "candidate":
                    return "cell " + frame.Candidates[row];
                case "ability_cell":
                    return "cell " + frame.AbilityCells[row];
                case "ability":
                    return frame.TryGetUsable(row, out Control.BrainUsable usable) ? usable.Kind + " " + usable.Label : null;
                default:
                    return null;
            }
        }

        public static string Describe(Thing thing)
        {
            if (thing == null)
            {
                return null;
            }

            return thing.ThingID + " " + thing.def.defName + " at " + thing.Position + (thing.Faction != null ? " of " + thing.Faction.Name : "");
        }

        [DebugAction("Smarter Combat AI", "Dump observation", actionType = DebugActionType.ToolMapForPawns, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DumpObservation(Pawn pawn)
        {
            ObservationSchema schema = Control.ModelHost.Model?.Schema;
            if (schema == null)
            {
                Messages.Message(Control.ModelHost.Status, MessageTypeDefOf.RejectInput, false);
                return;
            }

            try
            {
                using (var builder = new ObservationBuilder(schema) { RecordRawValues = true })
                {
                    builder.Build(pawn);
                    string directory = Path.Combine(GenFilePaths.ConfigFolderPath, "SmarterCombatAI", "observations");
                    Directory.CreateDirectory(directory);
                    string file = Path.Combine(directory, "obs_" + builder.Frame.Tick + "_" + pawn.ThingID + ".json");
                    File.WriteAllText(file, Dump(builder));
                    Log.Message("[SmarterCombatAI] " + pawn.LabelShort + "'s observation (" + schema.Format + ") written to " + file);
                }
            }
            catch (Exception e)
            {
                Log.Error("[SmarterCombatAI] could not dump " + pawn.LabelShort + "'s observation: " + e);
            }
        }
    }
}

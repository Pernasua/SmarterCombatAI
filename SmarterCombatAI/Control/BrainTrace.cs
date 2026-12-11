using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SmarterCombatAI.Brain.Control;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    public enum TraceKind : byte
    {
        Take,
        Release,
        Decision,
        Refused,
        Event,
        Shot,
        MeleeBlow,
        Fallback,
        Error,
    }

    /// <summary>One line of the trace.</summary>
    public struct TraceRecord
    {
        public int Tick;
        public int PawnId;
        public TraceKind Kind;

        /// <summary>The decision's kind, the event's name, or the shot's verb.</summary>
        public string What;

        /// <summary>The thing the record points at (target, shot's intended target), -1 for none.</summary>
        public int TargetId;

        public IntVec3 Cell;

        /// <summary>The pawn's own cell when the record was made.</summary>
        public IntVec3 PawnCell;

        /// <summary>For a decision: the job the pawn runs once it is applied, its target and its giver.</summary>
        public string JobDef;
        public int JobTargetId;
        public IntVec3 JobCell;
        public bool JobFromBrain;

        public string Note;
    }

    /// <summary>
    /// A record of what the brain did, for the in-game tests and the debug overlay: takes and
    /// releases, each decision with the job the pawn runs once it is applied, refusals, events,
    /// and the shots and melee blows of driven pawns. Off unless enabled; holds the last
    /// <see cref="Capacity"/> records.
    /// </summary>
    public static class BrainTrace
    {
        public const int Capacity = 20000;

        private static readonly List<TraceRecord> records = new List<TraceRecord>();
        private static int next;

        public static bool Enabled;

        public static int Count => records.Count;

        public static void Clear()
        {
            records.Clear();
            next = 0;
        }

        public static void Add(TraceRecord record)
        {
            if (!Enabled)
            {
                return;
            }

            if (records.Count < Capacity)
            {
                records.Add(record);
            }
            else
            {
                records[next] = record;
                next = (next + 1) % Capacity;
            }
        }

        public static void Simple(TraceKind kind, Pawn pawn, string what, Thing target = null, string note = null)
        {
            if (!Enabled)
            {
                return;
            }

            Add(new TraceRecord
            {
                Tick = Find.TickManager.TicksGame,
                PawnId = pawn?.thingIDNumber ?? -1,
                Kind = kind,
                What = what,
                TargetId = target?.thingIDNumber ?? -1,
                Cell = IntVec3.Invalid,
                PawnCell = pawn != null && pawn.Spawned ? pawn.Position : IntVec3.Invalid,
                JobCell = IntVec3.Invalid,
                Note = note,
            });
        }

        public static void Decision(Pawn pawn, BrainDecision decision, string note)
        {
            if (!Enabled)
            {
                return;
            }

            Job job = pawn.CurJob;
            Add(new TraceRecord
            {
                Tick = Find.TickManager.TicksGame,
                PawnId = pawn.thingIDNumber,
                Kind = TraceKind.Decision,
                What = decision.Kind.ToString(),
                TargetId = decision.Target.HasThing ? decision.Target.Thing.thingIDNumber : -1,
                Cell = DecisionCell(decision),
                PawnCell = pawn.Position,
                JobDef = job?.def?.defName,
                JobTargetId = job != null && job.targetA.HasThing ? job.targetA.Thing.thingIDNumber : -1,
                JobCell = job != null && job.targetA.IsValid && !job.targetA.HasThing ? job.targetA.Cell : IntVec3.Invalid,
                JobFromBrain = job != null && job.jobGiver is JobGiver_BrainIntent,
                Note = note,
            });
        }

        // A Move's cell, or the cell an Attack or a use targets on the ground.
        private static IntVec3 DecisionCell(BrainDecision decision)
        {
            if (decision.Kind == ActionKind.Move)
            {
                return decision.Cell;
            }

            return decision.Target.IsValid && !decision.Target.HasThing ? decision.Target.Cell : IntVec3.Invalid;
        }

        /// <summary>The records in order, oldest first.</summary>
        public static List<TraceRecord> Snapshot()
        {
            var list = new List<TraceRecord>(records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                list.Add(records[(next + i) % records.Count]);
            }

            return list;
        }

        /// <summary>The records as JSON lines, for the in-game tests' logs.</summary>
        public static string ToJsonLines()
        {
            var text = new StringBuilder();
            foreach (TraceRecord r in Snapshot())
            {
                text.Append("{\"tick\":").Append(r.Tick.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"pawn\":").Append(r.PawnId.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"kind\":\"").Append(r.Kind).Append('"')
                    .Append(",\"what\":").Append(Quote(r.What))
                    .Append(",\"target\":").Append(r.TargetId.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"cell\":").Append(Cell(r.Cell))
                    .Append(",\"at\":").Append(Cell(r.PawnCell))
                    .Append(",\"job\":").Append(Quote(r.JobDef))
                    .Append(",\"jobTarget\":").Append(r.JobTargetId.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"jobCell\":").Append(Cell(r.JobCell))
                    .Append(",\"jobFromBrain\":").Append(r.JobFromBrain ? "true" : "false")
                    .Append(",\"note\":").Append(Quote(r.Note))
                    .Append("}\n");
            }

            return text.ToString();
        }

        private static string Cell(IntVec3 cell) => cell.IsValid ? "[" + cell.x + "," + cell.z + "]" : "null";

        private static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }

            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
        }
    }
}

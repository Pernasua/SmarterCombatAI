using System;
using System.Diagnostics;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>
    /// Tracks time spent choosing pawns, building observations, running inference and starting jobs.
    /// </summary>
    public enum BudgetPart : byte
    {
        Control,
        Inputs,
        Forward,
        Jobs,
    }

    /// <summary>One reading of the meter.</summary>
    public struct BudgetReport
    {
        public int TicksMeasured;
        public double ControlMsPerTick;
        public double InputsMsPerTick;
        public double ForwardMsPerTick;
        public double JobsMsPerTick;
        public double TotalMsPerTick;

        /// <summary>Decisions per game second (60 ticks) over the window.</summary>
        public double DecisionsPerSecond;

        public double WorstTickMs;
        public int WorstTick;
        public double AllTimeWorstTickMs;
        public int AllTimeWorstTick;
        public long Decisions;
    }

    /// <summary>
    /// Keeps timings and decision counts for the last <see cref="WindowTicks"/> game ticks
    /// in a ring buffer so recording a sample requires no allocation.
    /// </summary>
    public sealed class BudgetMeter
    {
        public const int WindowTicks = 600;
        private const int Parts = 4;

        private readonly long[] partTicks = new long[WindowTicks * Parts];
        private readonly int[] decisions = new int[WindowTicks];
        private readonly int[] tickOf = new int[WindowTicks];
        private int head = -1;
        private int filled;
        private long totalDecisions;
        private double allTimeWorstMs;
        private int allTimeWorstTick = -1;

        public static double ToMilliseconds(long stopwatchTicks) => stopwatchTicks * 1000.0 / Stopwatch.Frequency;

        public static long Now() => Stopwatch.GetTimestamp();

        /// <summary>Starts the record of a game tick.</summary>
        public void BeginTick(int tick)
        {
            head = (head + 1) % WindowTicks;
            if (filled < WindowTicks)
            {
                filled++;
            }

            tickOf[head] = tick;
            decisions[head] = 0;
            int at = head * Parts;
            for (int p = 0; p < Parts; p++)
            {
                partTicks[at + p] = 0;
            }
        }

        /// <summary>Adds the time since <paramref name="startTimestamp"/> (from <see cref="Now"/>) to a part.</summary>
        public void AddSince(BudgetPart part, long startTimestamp)
        {
            Add(part, Stopwatch.GetTimestamp() - startTimestamp);
        }

        public void Add(BudgetPart part, long stopwatchTicks)
        {
            if (head < 0)
            {
                return;
            }

            partTicks[head * Parts + (int)part] += stopwatchTicks;
        }

        public void AddDecision()
        {
            if (head < 0)
            {
                return;
            }

            decisions[head]++;
            totalDecisions++;
        }

        /// <summary>Ends the tick's record, updating the all-time worst tick.</summary>
        public void EndTick()
        {
            if (head < 0)
            {
                return;
            }

            double ms = ToMilliseconds(TickTotal(head));
            if (ms > allTimeWorstMs)
            {
                allTimeWorstMs = ms;
                allTimeWorstTick = tickOf[head];
            }
        }

        public void Reset()
        {
            head = -1;
            filled = 0;
            totalDecisions = 0;
            allTimeWorstMs = 0;
            allTimeWorstTick = -1;
        }

        public BudgetReport Read()
        {
            var report = new BudgetReport
            {
                TicksMeasured = filled,
                AllTimeWorstTickMs = allTimeWorstMs,
                AllTimeWorstTick = allTimeWorstTick,
                Decisions = totalDecisions,
                WorstTick = -1,
            };
            if (filled == 0)
            {
                return report;
            }

            Span<long> sums = stackalloc long[Parts];
            sums.Clear();
            long decisionSum = 0;
            for (int slot = 0; slot < filled; slot++)
            {
                int at = slot * Parts;
                long total = 0;
                for (int p = 0; p < Parts; p++)
                {
                    long elapsed = partTicks[at + p];
                    sums[p] += elapsed;
                    total += elapsed;
                }

                decisionSum += decisions[slot];
                double ms = ToMilliseconds(total);
                if (ms > report.WorstTickMs || report.WorstTick < 0)
                {
                    report.WorstTickMs = ms;
                    report.WorstTick = tickOf[slot];
                }
            }

            report.ControlMsPerTick = ToMilliseconds(sums[(int)BudgetPart.Control]) / filled;
            report.InputsMsPerTick = ToMilliseconds(sums[(int)BudgetPart.Inputs]) / filled;
            report.ForwardMsPerTick = ToMilliseconds(sums[(int)BudgetPart.Forward]) / filled;
            report.JobsMsPerTick = ToMilliseconds(sums[(int)BudgetPart.Jobs]) / filled;
            report.TotalMsPerTick = report.ControlMsPerTick + report.InputsMsPerTick + report.ForwardMsPerTick +
                                    report.JobsMsPerTick;
            report.DecisionsPerSecond = decisionSum * 60.0 / filled;
            return report;
        }

        private long TickTotal(int slot)
        {
            int at = slot * Parts;
            long total = 0;
            for (int p = 0; p < Parts; p++)
            {
                total += partTicks[at + p];
            }

            return total;
        }
    }
}

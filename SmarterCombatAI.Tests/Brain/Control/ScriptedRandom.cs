using System.Collections.Generic;
using SmarterCombatAI.Brain.Control;

namespace SmarterCombatAI.Tests.Brain.Control
{
    /// <summary>A random source that answers from fixed queues, for tests.</summary>
    internal sealed class ScriptedRandom : IRandomSource
    {
        private readonly Queue<bool> chances = new Queue<bool>();
        private readonly Queue<int> ranges = new Queue<int>();

        public List<(int Min, int Max)> RangeCalls { get; } = new List<(int, int)>();

        public ScriptedRandom Chances(params bool[] values)
        {
            foreach (bool value in values)
            {
                chances.Enqueue(value);
            }

            return this;
        }

        public ScriptedRandom Ranges(params int[] values)
        {
            foreach (int value in values)
            {
                ranges.Enqueue(value);
            }

            return this;
        }

        public bool Chance(float chance) => chances.Dequeue();

        public int Range(int min, int max)
        {
            RangeCalls.Add((min, max));
            return ranges.Dequeue();
        }
    }
}

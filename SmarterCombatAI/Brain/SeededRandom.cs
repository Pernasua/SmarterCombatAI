using System;
using SmarterCombatAI.Brain.Control;

namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// A repeatable random source (SplitMix64), for sampling the action law with a seed:
    /// <c>ActionSelection.Sample(temperature, new SeededRandom(seed))</c> draws the same actions for the
    /// same observations every time.
    /// </summary>
    public sealed class SeededRandom : IRandomSource
    {
        private ulong state;

        public SeededRandom(ulong seed)
        {
            state = seed;
        }

        internal void Reset(ulong seed)
        {
            state = seed;
        }

        public bool Chance(float chance)
        {
            return NextDouble() < chance;
        }

        public int Range(int min, int max)
        {
            if (max <= min)
            {
                throw new ArgumentOutOfRangeException(nameof(max), max, "max must exceed min " + min);
            }

            return min + (int)(NextDouble() * ((long)max - min));
        }

        /// <summary>A uniform double in [0, 1) from the next 53 bits.</summary>
        public double NextDouble()
        {
            ulong z = state += 0x9e3779b97f4a7c15UL;
            z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
            z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53));
        }
    }
}

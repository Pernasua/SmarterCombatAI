using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The Use ability mask's rules that read no game state (rwsim env/mask.cpp legal_uses and
    /// build_ability_rows): a dual-target row's one destination set, and the ability rows' order.
    /// </summary>
    public static class UseAbilityMask
    {
        /// <summary>
        /// The destinations and first targets a dual-target row allows (formats.md, the action
        /// mask): <paramref name="allowed"/>[t] holds the destinations (bit c for ability cell row c)
        /// the usable's query accepts with first target t, empty for a target it refuses. The row
        /// allows the set held whole by the most first targets times its size, the earlier slot on
        /// ties, and every first target whose set holds it, so every pair the mask allows is legal.
        /// Returns false, allowing nothing, when no target has a destination.
        /// </summary>
        public static bool ChooseDestinations(uint[] allowed, bool[] targets, out uint destinations)
        {
            destinations = 0;
            Array.Clear(targets, 0, targets.Length);
            long bestScore = 0;
            int best = -1;
            for (int slot = 0; slot < allowed.Length; slot++)
            {
                uint set = allowed[slot];
                if (set == 0)
                {
                    continue;
                }

                long holders = 0;
                for (int other = 0; other < allowed.Length; other++)
                {
                    if ((allowed[other] & set) == set)
                    {
                        holders++;
                    }
                }

                long score = holders * PopCount(set);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = slot;
                }
            }

            if (best < 0)
            {
                return false;
            }

            destinations = allowed[best];
            for (int slot = 0; slot < allowed.Length; slot++)
            {
                targets[slot] = (allowed[slot] & destinations) == destinations;
            }

            return true;
        }

        /// <summary>
        /// The ability rows' order (formats.md "ability"): legal priority rows (turret orders in mount
        /// schemas) first, then the remaining usables with a legal use, then the available ones, then
        /// the rest, each group in the usables' order, the first <paramref name="maxRows"/>.
        /// <paramref name="order"/> receives the usables' indices.
        /// </summary>
        public static void OrderRows(IReadOnlyList<bool> legal, IReadOnlyList<bool> ready, int maxRows, List<int> order)
        {
            OrderRows(legal, ready, null, maxRows, order);
        }

        public static void OrderRows(IReadOnlyList<bool> legal, IReadOnlyList<bool> ready, IReadOnlyList<bool> priority,
            int maxRows, List<int> order)
        {
            order.Clear();
            int firstGroup = priority != null ? -1 : 0;
            for (int group = firstGroup; group < 3 && order.Count < maxRows; group++)
            {
                for (int i = 0; i < legal.Count && order.Count < maxRows; i++)
                {
                    int of = legal[i] && priority != null && priority[i] ? -1 : legal[i] ? 0 : ready[i] ? 1 : 2;
                    if (of == group)
                    {
                        order.Add(i);
                    }
                }
            }
        }

        public static int PopCount(uint bits)
        {
            int count = 0;
            while (bits != 0)
            {
                bits &= bits - 1;
                count++;
            }

            return count;
        }
    }
}

using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>Why the in-combat rule holds for a pawn, or <see cref="None"/> when it does not.</summary>
    public enum CombatReason : byte
    {
        None,
        ThreatOnMap,
        Targeted,
        RecentlyHarmed,
        RecentlyAttacked,
    }

    /// <summary>What the game says about one pawn's fight, gathered once per check.</summary>
    public struct CombatSignals
    {
        /// <summary>
        /// The seat's own gate: a colonist is drafted; a raider or ally is in a Lord toil and duty
        /// the control table gives to the brain (its combat toils).
        /// </summary>
        public bool SeatGate;

        /// <summary>Cells to the nearest hostile active threat that is not downed; infinity when none.</summary>
        public float NearestThreatDistance;

        /// <summary>A hostile active threat is aiming at, attacking or moving to attack the pawn, from any distance.</summary>
        public bool TargetedByThreat;

        /// <summary>Ticks since violence last harmed the pawn (Pawn_MindState.lastHarmTick).</summary>
        public int TicksSinceHarmed;

        /// <summary>Ticks since the pawn last attacked (Pawn_MindState.lastAttackTargetTick).</summary>
        public int TicksSinceAttacked;
    }

    /// <summary>
    /// "In combat" (the brain overrides only while the pawn is in combat). The brain may take a
    /// pawn only when its seat's gate holds (drafted for a colonist, a combat toil of its Lord for
    /// a raider or an ally) and one of these does:
    ///   - any hostile, non-downed active threat is on the map (at any distance);
    ///   - a hostile active threat targets the pawn;
    ///   - violence harmed the pawn, or the pawn attacked, within the engagement memory (ticks).
    /// Leaving combat hands the pawn back to the vanilla AI.
    /// </summary>
    public static class InCombatRule
    {
        public const int DefaultEngagementMemoryTicks = 600;

        public static CombatReason Evaluate(CombatSignals signals, int engagementMemoryTicks)
        {
            if (!signals.SeatGate)
            {
                return CombatReason.None;
            }

            if (!float.IsPositiveInfinity(signals.NearestThreatDistance))
            {
                return CombatReason.ThreatOnMap;
            }

            if (signals.TargetedByThreat)
            {
                return CombatReason.Targeted;
            }

            if (signals.TicksSinceHarmed >= 0 && signals.TicksSinceHarmed <= engagementMemoryTicks)
            {
                return CombatReason.RecentlyHarmed;
            }

            if (signals.TicksSinceAttacked >= 0 && signals.TicksSinceAttacked <= engagementMemoryTicks)
            {
                return CombatReason.RecentlyAttacked;
            }

            return CombatReason.None;
        }
    }

    /// <summary>
    /// The simulator's turn order (rwsim env/decision.hpp shuffle_turn_order): teammates due on
    /// the same tick decide in a Fisher-Yates order, so each sees the intents its teammates chose
    /// earlier that tick.
    /// </summary>
    public static class TurnOrder
    {
        public static void Shuffle<T>(IList<T> order, IRandomSource random)
        {
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = random.Range(0, i + 1);
                T swap = order[i];
                order[i] = order[j];
                order[j] = swap;
            }
        }
    }
}

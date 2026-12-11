using System;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>
    /// What happens to a pawn that makes it decide before its floor (DESIGN.md "When a pawn
    /// decides"; rwsim env/decision.hpp DecisionEvent, same order and meaning).
    /// </summary>
    public enum DecisionEvent : byte
    {
        Arrived,
        PathFailed,
        IntentFailed,
        BurstEnded,
        Hit,
        TargetDown,
        EnemyEntered,
        EnemyLeft,
        PlanChanged,
        EffectChanged,
        MeleeThreat,
        Hazard,
        GotUp,
        AbilityReady,
        TurretFired,
        TurretReloading,
        TurretThreat,
        TurretDamaged,
        TurretLost,
        GearDone,
    }

    /// <summary>
    /// When one pawn decides next (rwsim env/decision.hpp DecisionScheduler, one slot): at least
    /// every floor ticks since its last decision, and once each event's tick plus the tier's
    /// reaction ticks has passed. A pawn that never decided is due at once. Holds no allocation per
    /// event once its small buffer has grown.
    /// </summary>
    public sealed class DecisionClock
    {
        /// <summary>DESIGN.md's floor: at least every 30 ticks since the last decision.</summary>
        public const int DefaultFloorTicks = 30;

        private int[] arrivalTicks = new int[8];
        private int[] eventTicks = new int[8];
        private int count;

        /// <summary>The tick of the last decision, -1 before the first.</summary>
        public int LastDecisionTick { get; private set; } = -1;

        public int PendingEvents => count;

        /// <summary>The first tick a pending event reaches the pawn, or -1 when none is pending.</summary>
        public int NextArrival => count > 0 ? arrivalTicks[0] : -1;

        /// <summary>Forgets every decision and event, as for a pawn the brain takes again.</summary>
        public void Reset()
        {
            LastDecisionTick = -1;
            count = 0;
        }

        /// <summary>An event during the tick reaches the pawn reactionTicks later.</summary>
        public void Notify(int tick, int reactionTicks)
        {
            int arrival = tick + Math.Max(reactionTicks, 0);
            int at = 0;
            while (at < count && arrivalTicks[at] < arrival)
            {
                at++;
            }

            if (at < count && arrivalTicks[at] == arrival)
            {
                // An earlier event already arrives then; it keeps the earlier event tick.
                return;
            }

            if (count == arrivalTicks.Length)
            {
                Array.Resize(ref arrivalTicks, count * 2);
                Array.Resize(ref eventTicks, count * 2);
            }

            Array.Copy(arrivalTicks, at, arrivalTicks, at + 1, count - at);
            Array.Copy(eventTicks, at, eventTicks, at + 1, count - at);
            arrivalTicks[at] = arrival;
            eventTicks[at] = tick;
            count++;
        }

        public bool Due(int tick, int floorTicks)
        {
            if (LastDecisionTick < 0 || tick - LastDecisionTick >= floorTicks)
            {
                return true;
            }

            return count > 0 && arrivalTicks[0] <= tick;
        }

        /// <summary>
        /// The pawn decided at the tick: the events that reached it are used. Returns the tick of
        /// the earliest of them, -1 when none had (a decision at the floor).
        /// </summary>
        public int Decided(int tick)
        {
            LastDecisionTick = tick;
            int used = 0;
            while (used < count && arrivalTicks[used] <= tick)
            {
                used++;
            }

            int earliest = used > 0 ? eventTicks[0] : -1;
            Array.Copy(arrivalTicks, used, arrivalTicks, 0, count - used);
            Array.Copy(eventTicks, used, eventTicks, 0, count - used);
            count -= used;
            return earliest;
        }

        /// <summary>The pawn cannot decide now (downed, gone, released): its pending events are dropped.</summary>
        public void DropEvents()
        {
            count = 0;
        }
    }
}

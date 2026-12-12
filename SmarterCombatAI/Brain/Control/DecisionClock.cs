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
    /// A new pawn is due immediately. Its next decision becomes due at the regular interval
    /// or when a combat event reaches it. Waiting for a turn never consumes an event.
    /// </summary>
    public sealed class DecisionClock
    {
        /// <summary>The interval used during training, before event and skill adjustments.</summary>
        public const int DefaultFloorTicks = 30;

        private int[] arrivalTicks = new int[8];
        private int[] eventTicks = new int[8];
        private int count;
        private int? waitingSince;

        internal int WaitingSince(int tick)
        {
            waitingSince ??= tick;
            return waitingSince.Value;
        }

        /// <summary>The tick of the last decision, -1 before the first.</summary>
        public int LastDecisionTick { get; private set; } = -1;

        public int PendingEvents => count;

        /// <summary>The first tick a pending event reaches the pawn, or -1 when none is pending.</summary>
        public int NextArrival => count > 0 ? arrivalTicks[0] : -1;

        /// <summary>Forgets every decision and event, as for a pawn the brain takes again.</summary>
        public void Reset()
        {
            waitingSince = null;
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
            waitingSince = null;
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
            waitingSince = null;
            count = 0;
        }
    }
}

using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Tracks the last hostile shot aimed at each pawn, including Combat Extended projectiles
    /// and instant shots. The self row uses its origin for 300 ticks. Never saved.
    /// </summary>
    public sealed class IncomingFire : GameComponent
    {
        private readonly Dictionary<int, Shot> lastShot = new Dictionary<int, Shot>();

        public IncomingFire(Game game)
        {
        }

        public static IncomingFire Current => Verse.Current.Game?.GetComponent<IncomingFire>();

        /// <summary>The last hostile shot at the pawn: its tick and origin cell; false before one.</summary>
        public bool TryGetLast(Pawn pawn, out int tick, out IntVec3 from)
        {
            if (lastShot.TryGetValue(pawn.thingIDNumber, out Shot shot))
            {
                tick = shot.Tick;
                from = shot.From;
                return true;
            }

            tick = -1;
            from = IntVec3.Invalid;
            return false;
        }

        internal void Record(Thing launcher, IntVec3 origin, LocalTargetInfo intendedTarget)
        {
            if (intendedTarget.Thing is not Pawn target || launcher == null || !launcher.HostileTo(target))
                return;

            lastShot[target.thingIDNumber] = new Shot { Tick = Find.TickManager.TicksGame, From = origin };
        }

        private struct Shot
        {
            public int Tick;
            public IntVec3 From;
        }
    }
}

using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The last shot a hostile launcher fired at each pawn (rwsim env note_incoming_fire): the projectile's
    /// intended target, the tick and the launch origin's cell, recorded as Projectile.Launch runs. The
    /// self row turns it into the direction of incoming fire for 300 ticks. Kept for the game being
    /// played, never saved.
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

        internal void Record(Thing launcher, Vector3 origin, LocalTargetInfo intendedTarget)
        {
            Pawn target = intendedTarget.Thing as Pawn;
            if (target == null || launcher == null || !launcher.HostileTo(target))
            {
                return;
            }

            lastShot[target.thingIDNumber] = new Shot { Tick = Find.TickManager.TicksGame, From = origin.ToIntVec3() };
        }

        private struct Shot
        {
            public int Tick;
            public IntVec3 From;
        }
    }

    [HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch),
        new[] { typeof(Thing), typeof(Vector3), typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef) })]
    internal static class ProjectileLaunchPatch
    {
        private static void Postfix(Thing launcher, Vector3 origin, LocalTargetInfo intendedTarget)
        {
            IncomingFire.Current?.Record(launcher, origin, intendedTarget);
        }
    }

}

using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>Report each failure once until this pawn or director completes a successful cycle.</summary>
    internal sealed class FailureStreak
    {
        private HashSet<(string Stage, Type Error)> reported;

        internal bool First(string stage, Exception error)
        {
            reported ??= new();
            return reported.Add((stage, error.GetType()));
        }

        internal void Reset() => reported = null;
    }
}

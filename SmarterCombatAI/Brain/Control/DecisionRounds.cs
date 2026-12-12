using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Control
{
    // Rebuild eligibility every tick. Only the clock remembers how long a pawn has waited,
    // so player orders, releases and deaths never leave work in a queue.
    internal sealed class DecisionRounds<T>
    {
        internal const int DecisionsPerTick = 2;

        private readonly Dictionary<int, List<Candidate>> byTeam = new Dictionary<int, List<Candidate>>();
        private readonly List<int> teams = new List<int>();
        private readonly List<T> current = new List<T>(DecisionsPerTick);
        private int tick;
        private int remaining;
        private int? nextTeam;

        public IReadOnlyList<T> Current => current;
        public bool HasCandidates => teams.Count > 0;

        public void BeginTick(int gameTick)
        {
            BeginTick(gameTick, DecisionsPerTick);
        }

        public void BeginTick(int gameTick, int budget)
        {
            foreach (int team in teams)
            {
                byTeam[team].Clear();
            }
            teams.Clear();
            current.Clear();
            tick = gameTick;
            remaining = budget > 0 ? budget : DecisionsPerTick;
        }

        public void Offer(int team, T pawn, DecisionClock clock, int floorTicks, Predicate<T> eligible)
        {
            if (!clock.Due(tick, floorTicks) || !eligible(pawn))
            {
                return;
            }

            if (!byTeam.TryGetValue(team, out List<Candidate> waiting))
            {
                waiting = new List<Candidate>();
                byTeam.Add(team, waiting);
            }

            if (waiting.Count == 0)
            {
                teams.Add(team);
            }

            waiting.Add(new Candidate(pawn, clock.WaitingSince(tick)));
        }

        public void Shuffle(IRandomSource random)
        {
            foreach (int team in teams)
            {
                TurnOrder.Shuffle(byTeam[team], random);
            }
        }

        public bool TakeRound()
        {
            current.Clear();
            if (remaining == 0 || teams.Count == 0) return false;

            // One decision per team before any team gets a second. Resume a partial round
            // with the first team that missed its turn.
            int index = nextTeam.HasValue ? teams.IndexOf(nextTeam.Value) : 0;
            if (index < 0) index = 0;
            nextTeam = null;
            for (int i = 0; i < teams.Count; i++)
            {
                var waiting = byTeam[teams[index]];
                index = (index + 1) % teams.Count;
                if (waiting.Count == 0) continue;

                current.Add(TakeOldest(waiting));
                remaining--;
                if (remaining == 0)
                {
                    nextTeam = teams[index];
                    break;
                }
            }
            return current.Count > 0;
        }

        private static T TakeOldest(List<Candidate> waiting)
        {
            int oldest = 0;
            for (int i = 1; i < waiting.Count; i++)
            {
                if (waiting[i].Since < waiting[oldest].Since)
                {
                    oldest = i;
                }
            }

            T pawn = waiting[oldest].Pawn;
            waiting.RemoveAt(oldest);
            return pawn;
        }

        private readonly record struct Candidate(T Pawn, int Since);
    }
}

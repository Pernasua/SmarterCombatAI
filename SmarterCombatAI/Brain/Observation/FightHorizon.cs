namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The context row's fight clock and seat as the game shows them (docs/observation.md, the parity
    /// contract): every fight has a horizon from its start, as every training episode had a timeout, and
    /// the clock shown stops where training's episodes ended, so the brain never sees a state training
    /// never had.
    /// </summary>
    public static class FightHorizon
    {
        /// <summary>The elapsed ticks shown: the fight's, up to the cap and a tick before the horizon.</summary>
        public static int ShownElapsed(int elapsed, int cap, int horizon)
        {
            int limit = cap < horizon - 1 ? cap : horizon - 1;
            if (elapsed < 0)
            {
                return 0;
            }

            return elapsed < limit ? elapsed : limit;
        }

        /// <summary>The ticks left of the horizon after the shown elapsed ticks, never below 0.</summary>
        public static int TicksLeft(int shownElapsed, int horizon) => horizon - shownElapsed > 0 ? horizon - shownElapsed : 0;

        /// <summary>
        /// The seat column training paired with each role (the schema's labels raider, ally, colonist):
        /// a raid's defenders were colonists, its attackers and both teams of a skirmish raiders.
        /// </summary>
        public static int SeatIndex(TeamRole role) => role == TeamRole.Defender ? 2 : 0;
    }
}

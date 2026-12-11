namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// A team's part in the fight (rwsim env/episode.hpp TeamRole), the context row's role, in the
    /// schema's label order: attackers lose at a raid's timeout, defenders win it, skirmishers both
    /// lose it.
    /// </summary>
    public enum TeamRole : byte
    {
        Attacker,
        Defender,
        Skirmisher,
    }

    /// <summary>
    /// The reward dials the context row shows (rwsim-env-config-1 team members value_of_lives,
    /// base_protection_weight and spite_weight): the same weights play every seat by reading what the
    /// pawn's side values.
    /// </summary>
    public readonly struct RewardDials
    {
        public RewardDials(float valueOfLives, float baseProtectionWeight, float spiteWeight)
        {
            ValueOfLives = valueOfLives;
            BaseProtectionWeight = baseProtectionWeight;
            SpiteWeight = spiteWeight;
        }

        public float ValueOfLives { get; }

        public float BaseProtectionWeight { get; }

        public float SpiteWeight { get; }

        /// <summary>
        /// The dials the trainer gave each role in its library episodes (trainer
        /// src/games/rimworld/scenarios.cpp, make_library_episode): a raid's defenders 0.50, 0.25 and 0,
        /// its attackers 0.08, 0 and 0.30, and both teams of a skirmish 0.08, 0 and 0.
        /// </summary>
        public static RewardDials TrainerDefault(TeamRole role)
        {
            switch (role)
            {
                case TeamRole.Attacker: return new RewardDials(0.08f, 0f, 0.30f);
                case TeamRole.Defender: return new RewardDials(0.50f, 0.25f, 0f);
                default: return new RewardDials(0.08f, 0f, 0f);
            }
        }
    }
}

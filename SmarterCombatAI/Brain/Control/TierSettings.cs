using System;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>The named tier presets (rwsim env/tier.hpp), the readable ladder plus Unshackled.</summary>
    public enum TierPreset : byte
    {
        High,
        Unshackled,
        Medium,
        Low,
    }

    /// <summary>A seat's tier setting: the game's difficulty, or a named preset.</summary>
    public enum TierChoice : byte
    {
        FollowDifficulty,
        High,
        Unshackled,
        Medium,
        Low,
    }

    /// <summary>
    /// Difficulty tiers (DESIGN.md "Difficulty tiers"; rwsim env/tier.hpp and tier.cpp): human-like
    /// limits on the one strong brain, with the simulator's presets value for value. The decision
    /// schedule applies <see cref="ReactionTicks"/>, and a model's decisions
    /// <see cref="ExecutionNoise"/> and <see cref="MinSwitchTicks"/>; the observation builder
    /// applies <see cref="MaxEnemies"/>, <see cref="MaxCandidates"/> and <see cref="SeeIntents"/>.
    /// </summary>
    public sealed class TierSettings
    {
        public static readonly TierSettings High = new TierSettings(TierPreset.High, 6, 16, 32, true, true, 0.02f, 20, 0.08f);
        public static readonly TierSettings Unshackled = new TierSettings(TierPreset.Unshackled, 0, 16, 32, true, true, 0f, 0, 0f);
        public static readonly TierSettings Medium = new TierSettings(TierPreset.Medium, 24, 6, 12, true, false, 0.1f, 12, 0.15f);
        public static readonly TierSettings Low = new TierSettings(TierPreset.Low, 60, 3, 3, false, false, 0.25f, 6, 0.25f);

        private TierSettings(TierPreset preset, int reactionTicks, int maxEnemies, int maxCandidates, bool seeIntents,
            bool seePlans, float executionNoise, int minSwitchTicks, float temperature, int decisionFloorTicks = DecisionClock.DefaultFloorTicks)
        {
            Preset = preset;
            ReactionTicks = reactionTicks;
            MaxEnemies = maxEnemies;
            MaxCandidates = maxCandidates;
            SeeIntents = seeIntents;
            SeePlans = seePlans;
            ExecutionNoise = executionNoise;
            MinSwitchTicks = minSwitchTicks;
            Temperature = temperature;
            DecisionFloorTicks = decisionFloorTicks;
        }

        public TierPreset Preset { get; }

        public float Temperature { get; }

        public int DecisionFloorTicks { get; }

        /// <summary>Reaction: ticks between an event and the first decision that can use it.</summary>
        public int ReactionTicks { get; }

        /// <summary>Attention: how many enemies the pawn considers.</summary>
        public int MaxEnemies { get; }

        /// <summary>Attention: how many candidate cells it considers (row 0, the current cell, always counts).</summary>
        public int MaxCandidates { get; }

        /// <summary>Coordination: whether teammates' intents are visible.</summary>
        public bool SeeIntents { get; }

        /// <summary>Coordination: whether squad plans are visible.</summary>
        public bool SeePlans { get; }

        /// <summary>Execution: the chance per decision that the chosen action becomes a random legal one.</summary>
        public float ExecutionNoise { get; }

        /// <summary>Discipline: a new intent within this many ticks of the last change is refused.</summary>
        public int MinSwitchTicks { get; }

        public string Name => Preset.ToString().ToLowerInvariant();

        public static TierSettings Of(TierPreset preset)
        {
            switch (preset)
            {
                case TierPreset.High: return High;
                case TierPreset.Unshackled: return Unshackled;
                case TierPreset.Medium: return Medium;
                case TierPreset.Low: return Low;
                default: throw new ArgumentOutOfRangeException(nameof(preset), preset, null);
            }
        }

        /// <summary>
        /// The tier the game's difficulty gives (DESIGN.md "The game's difficulty sets the tier"),
        /// read from the threat scale, which every preset sets and custom settings change: Peaceful
        /// (0.1) and Community builder (0.3) are low, Adventure story (0.6) medium, and Strive to
        /// survive (1), Blood and dust (1.55) and Losing is fun (2.2) high. Unshackled is opt-in
        /// only and never follows from the difficulty. Phase 9 sets the final ladder.
        /// </summary>
        public static TierPreset ForThreatScale(float threatScale)
        {
            if (threatScale < 0.45f)
            {
                return TierPreset.Low;
            }

            return threatScale < 0.8f ? TierPreset.Medium : TierPreset.High;
        }

        /// <summary>Applies the pawn's proficiency to execution while keeping the seat's attention and coordination.</summary>
        public static TierSettings ForPawn(TierChoice choice, float threatScale, int floorTicks, bool mechanoid,
            bool scaleHumanSkill, float proficiency, TierSettings previous = null)
        {
            if (mechanoid || choice == TierChoice.Unshackled)
            {
                return Unshackled;
            }

            TierSettings baseline = Resolve(choice, threatScale);
            proficiency = Math.Max(0f, Math.Min(1f, proficiency));
            float novice = scaleHumanSkill ? Math.Max(0f, 1f - proficiency / 0.25f) : 0f;
            float veteran = scaleHumanSkill ? Math.Max(0f, (proficiency - 0.55f) / 0.45f) : 0f;
            int reaction = (int)Math.Round(baseline.ReactionTicks * (1f - veteran) + novice * 18f);
            int floor = (int)Math.Round(floorTicks - veteran * Math.Max(0, floorTicks - DecisionClock.DefaultFloorTicks) + novice * 24f);
            float noise = baseline.ExecutionNoise * (1f - veteran) + novice * 0.1f;
            float temperature = scaleHumanSkill ? baseline.Temperature * (1f - veteran) + novice * 0.15f : 0f;
            if (Matches(baseline))
            {
                return baseline;
            }

            if (Matches(previous))
            {
                return previous;
            }

            return new TierSettings(baseline.Preset, reaction, baseline.MaxEnemies, baseline.MaxCandidates,
                baseline.SeeIntents, baseline.SeePlans, noise, baseline.MinSwitchTicks, temperature, floor);

            bool Matches(TierSettings tier) => tier != null && tier.Preset == baseline.Preset && tier.ReactionTicks == reaction
                                               && tier.DecisionFloorTicks == floor && tier.ExecutionNoise == noise
                                               && tier.Temperature == temperature;
        }

        /// <summary>The tier of a seat's setting at the game's threat scale.</summary>
        public static TierSettings Resolve(TierChoice choice, float threatScale)
        {
            switch (choice)
            {
                case TierChoice.FollowDifficulty: return Of(ForThreatScale(threatScale));
                case TierChoice.High: return High;
                case TierChoice.Unshackled: return Unshackled;
                case TierChoice.Medium: return Medium;
                case TierChoice.Low: return Low;
                default: throw new ArgumentOutOfRangeException(nameof(choice), choice, null);
            }
        }
    }
}

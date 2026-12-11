using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using Verse;

namespace SmarterCombatAI.Demos
{
    internal sealed class DemoPreferences : IExposable
    {
        private DemoMatchup matchup = DemoOptions.Default.Matchup;
        private DemoSide side = DemoOptions.Default.Side;
        private TierChoice tier = DemoOptions.Default.Tier;
        private int seed = DemoOptions.Default.Seed;
        private int squadSize = DemoOptions.Default.SquadSize;
        private string sceneName;
        private int categoryFilter;

        public DemoPreferences()
        {
        }

        internal DemoOptions Options => new(matchup, side, tier, seed, squadSize);
        internal string SceneName => sceneName;
        internal int CategoryFilter => categoryFilter;

        internal void Remember(DemoOptions options, string scene, int category)
        {
            matchup = options.Matchup;
            side = options.Side;
            tier = options.Tier;
            seed = options.Seed;
            squadSize = options.SquadSize;
            sceneName = scene;
            categoryFilter = category;
        }

        public void ExposeData()
        {
            DemoOptions defaults = DemoOptions.Default;
            Scribe_Values.Look(ref matchup, "matchup", defaults.Matchup);
            Scribe_Values.Look(ref side, "side", defaults.Side);
            Scribe_Values.Look(ref tier, "tier", defaults.Tier);
            Scribe_Values.Look(ref seed, "seed", defaults.Seed);
            Scribe_Values.Look(ref squadSize, "squadSize", defaults.SquadSize);
            Scribe_Values.Look(ref sceneName, "scene");
            Scribe_Values.Look(ref categoryFilter, "categoryFilter");
        }
    }
}

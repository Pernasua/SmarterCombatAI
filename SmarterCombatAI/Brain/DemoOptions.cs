using SmarterCombatAI.Brain.Control;

namespace SmarterCombatAI.Brain
{
    internal enum DemoSide { Attackers, Defenders }
    internal enum DemoController { Sca, Vanilla, Player }
    internal enum DemoMatchup { ScaVsVanilla, ScaVsSca, PlayerVsSca, PlayerVsVanilla }

    internal readonly record struct DemoOptions(DemoMatchup Matchup, DemoSide Side, TierChoice Tier, int Seed, int SquadSize)
    {
        internal static DemoOptions Default => new(DemoMatchup.ScaVsVanilla, DemoSide.Attackers, TierChoice.Unshackled, 1, 4);

        internal bool IncludesPlayer => Matchup == DemoMatchup.PlayerVsSca || Matchup == DemoMatchup.PlayerVsVanilla;
        internal bool UsesSca => Matchup != DemoMatchup.PlayerVsVanilla;
        internal bool OpponentIsBrain => Opponent == DemoController.Sca;

        internal DemoOptions WithControllers(bool play, bool opponentIsBrain) => this with
        {
            Matchup = (play, opponentIsBrain) switch
            {
                (true, true) => DemoMatchup.PlayerVsSca,
                (true, false) => DemoMatchup.PlayerVsVanilla,
                (false, true) => DemoMatchup.ScaVsSca,
                (false, false) => DemoMatchup.ScaVsVanilla,
            },
        };

        internal DemoController Attackers => Side == DemoSide.Attackers ? FirstController : Opponent;
        internal DemoController Defenders => Side == DemoSide.Defenders ? FirstController : Opponent;

        private DemoController FirstController => IncludesPlayer ? DemoController.Player : DemoController.Sca;

        private DemoController Opponent => Matchup == DemoMatchup.ScaVsSca || Matchup == DemoMatchup.PlayerVsSca
            ? DemoController.Sca
            : DemoController.Vanilla;

        internal DemoOptions ForManhunters() => this with
        {
            Matchup = IncludesPlayer ? DemoMatchup.PlayerVsVanilla : DemoMatchup.ScaVsVanilla,
            Side = DemoSide.Defenders,
        };
    }
}

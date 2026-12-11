using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain
{
    public sealed class DemoOptionsTests
    {
        [Fact]
        public void MatchupsAssignBothControllers()
        {
            Check(DemoMatchup.ScaVsVanilla, DemoSide.Attackers, DemoController.Sca, DemoController.Vanilla);
            Check(DemoMatchup.ScaVsVanilla, DemoSide.Defenders, DemoController.Vanilla, DemoController.Sca);
            Check(DemoMatchup.ScaVsSca, DemoSide.Attackers, DemoController.Sca, DemoController.Sca);
            Check(DemoMatchup.PlayerVsSca, DemoSide.Attackers, DemoController.Player, DemoController.Sca);
            Check(DemoMatchup.PlayerVsSca, DemoSide.Defenders, DemoController.Sca, DemoController.Player);
            Check(DemoMatchup.PlayerVsVanilla, DemoSide.Attackers, DemoController.Player, DemoController.Vanilla);
            Check(DemoMatchup.PlayerVsVanilla, DemoSide.Defenders, DemoController.Vanilla, DemoController.Player);
        }

        private static void Check(DemoMatchup matchup, DemoSide side, DemoController attackers, DemoController defenders)
        {
            var options = new DemoOptions(matchup, side, TierChoice.Medium, 37, 6);

            Assert.Equal(attackers, options.Attackers);
            Assert.Equal(defenders, options.Defenders);
            Assert.Equal(attackers == DemoController.Sca || defenders == DemoController.Sca, options.UsesSca);
        }

        [Fact]
        public void SwitchingBetweenWatchAndPlayKeepsOpponentAndSide()
        {
            var spectator = new DemoOptions(DemoMatchup.ScaVsSca, DemoSide.Defenders, TierChoice.High, 81452, 8);
            DemoOptions player = spectator.WithControllers(play: true, opponentIsBrain: true);
            Assert.Equal(DemoController.Player, player.Defenders);
            Assert.Equal(DemoController.Sca, player.Attackers);
            Assert.Equal(spectator, player.WithControllers(play: false, opponentIsBrain: true));

            DemoOptions vanilla = player.WithControllers(play: true, opponentIsBrain: false);
            Assert.Equal(DemoController.Vanilla, vanilla.Attackers);
            Assert.False(vanilla.UsesSca);
            Assert.Equal(spectator with { Matchup = DemoMatchup.ScaVsVanilla },
                vanilla.WithControllers(play: false, opponentIsBrain: false));
        }

        [Fact]
        public void ManhunterAdaptationKeepsTheChosenOptionsForOtherScenes()
        {
            var options = new DemoOptions(DemoMatchup.PlayerVsSca, DemoSide.Attackers, TierChoice.Low, -243, 8);

            DemoOptions swarm = options.ForManhunters();

            Assert.Equal(DemoController.Vanilla, swarm.Attackers);
            Assert.Equal(DemoController.Player, swarm.Defenders);
            Assert.Equal(-243, swarm.Seed);
            Assert.Equal(8, swarm.SquadSize);
            Assert.Equal(TierChoice.Low, swarm.Tier);
            Assert.Equal(DemoController.Player, options.Attackers);
            Assert.Equal(DemoController.Sca, options.Defenders);

            DemoOptions spectator = DemoOptions.Default.ForManhunters();
            Assert.Equal(DemoController.Vanilla, spectator.Attackers);
            Assert.Equal(DemoController.Sca, spectator.Defenders);
        }
    }
}

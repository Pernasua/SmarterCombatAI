using System.Collections.Generic;
using System.Linq;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class AbilityCellSelectionTests
    {
        [Fact]
        public void AGeneratorKeepsItsFirstSixDistinctCells()
        {
            var lists = new AbilityCellLists();
            foreach (int cell in new[] { 5, 6, 5, 7, 8, 9, 10, 11, 12 })
            {
                lists.Add(AbilityCellGenerator.Enemy, cell);
            }

            Assert.Equal(new[] { 5, 6, 7, 8, 9, 10 }, lists.Of(AbilityCellGenerator.Enemy));
        }

        [Fact]
        public void RowsTakeEachGeneratorsBestCellThenEachSecondAndALaterRowGainsDeeperBits()
        {
            var lists = new AbilityCellLists();
            lists.Add(AbilityCellGenerator.Self, 1);
            lists.Add(AbilityCellGenerator.Enemy, 2);
            lists.Add(AbilityCellGenerator.Enemy, 3);
            lists.Add(AbilityCellGenerator.Cluster, 2);
            lists.Add(AbilityCellGenerator.Cluster, 4);
            lists.Add(AbilityCellGenerator.BesideAlly, 5);
            lists.Add(AbilityCellGenerator.BesideAlly, 6);
            lists.Add(AbilityCellGenerator.BesideAlly, 3);
            var rows = new List<AbilityCellPick>();

            lists.Select(32, rows);

            // Depth 0: self 1, enemy 2, cluster 2 (taken: a bit), beside_ally 5; depth 1: enemy 3,
            // cluster 4, beside_ally 6; depth 2: beside_ally 3 (taken: a bit).
            Assert.Equal(new[] { 1, 2, 5, 3, 4, 6 }, rows.Select(r => r.Cell));
            Assert.Equal(Bits(AbilityCellGenerator.Enemy, AbilityCellGenerator.Cluster), rows[1].Generators);
            Assert.Equal(AbilityCellGenerator.Enemy, rows[3].Generator);
            Assert.Equal(Bits(AbilityCellGenerator.Enemy, AbilityCellGenerator.BesideAlly), rows[3].Generators);

            // With room for three rows, cell 3 is never taken, and the post-pass still marks
            // cell 2 with every list that holds it.
            lists.Select(3, rows);
            Assert.Equal(new[] { 1, 2, 5 }, rows.Select(r => r.Cell));
            Assert.Equal(Bits(AbilityCellGenerator.Enemy, AbilityCellGenerator.Cluster), rows[1].Generators);
        }

        [Fact]
        public void APostPassBitComesFromAListTheRoundRobinNeverReached()
        {
            var lists = new AbilityCellLists();
            lists.Add(AbilityCellGenerator.Self, 1);
            lists.Add(AbilityCellGenerator.Enemy, 2);
            for (int cell = 10; cell < 15; cell++)
            {
                lists.Add(AbilityCellGenerator.Candidate, cell);
            }

            lists.Add(AbilityCellGenerator.Candidate, 1);
            var rows = new List<AbilityCellPick>();

            lists.Select(2, rows);

            Assert.Equal(new[] { 1, 2 }, rows.Select(r => r.Cell));
            Assert.Equal(Bits(AbilityCellGenerator.Self, AbilityCellGenerator.Candidate), rows[0].Generators);
        }

        [Fact]
        public void NeedsFollowTheUsablesFamiliesAndTargets()
        {
            var needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.Damage), 3.9f, 30f, dual: false, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.Enemy, AbilityCellGenerator.Cluster), needs.Generators);
            Assert.Equal(3.9f, needs.AreaRadius);

            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.Stun), 0f, 20f, dual: false, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.Enemy), needs.Generators);

            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.TeleportOrJump), 0f, 19.9f, dual: false, pickup: false);
            needs.Add(Effects(EffectFamily.TeleportOrJump), 0f, 25f, dual: false, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.BeyondWall, AbilityCellGenerator.Candidate, AbilityCellGenerator.BesideEnemy),
                needs.Generators);
            Assert.Equal(25f, needs.JumpRange);

            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.Smoke), 3.5f, 0f, dual: false, pickup: false);
            needs.Add(Effects(EffectFamily.Wallraise), 0f, 25f, dual: false, pickup: false);
            needs.Add(Effects(EffectFamily.SpawnTurret), 0f, 5f, dual: false, pickup: false);
            needs.Add(Effects(EffectFamily.ShieldBubble), 5f, 0f, dual: false, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.Self, AbilityCellGenerator.FireLine, AbilityCellGenerator.Enemy,
                AbilityCellGenerator.Choke, AbilityCellGenerator.Flank, AbilityCellGenerator.Candidate, AbilityCellGenerator.BesideAlly),
                needs.Generators);
            Assert.Equal(5f, needs.AreaRadius);

            // A skip (dual), a carry and a pick-up ask only for their own cells, and no radius.
            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.TeleportOrJump, EffectFamily.Stun), 9f, 27f, dual: true, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.BesideAlly, AbilityCellGenerator.BesideEnemy, AbilityCellGenerator.Candidate),
                needs.Generators);
            Assert.Equal(0f, needs.AreaRadius);
            Assert.Equal(0f, needs.JumpRange);

            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.CarryDowned), 0f, 0f, dual: true, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.Candidate), needs.Generators);

            needs = new AbilityCellNeeds();
            needs.Add(0, 0f, 0f, dual: false, pickup: true);
            Assert.Equal(Bits(AbilityCellGenerator.Weapon), needs.Generators);

            needs = new AbilityCellNeeds();
            needs.Add(0, 0f, 0f, dual: false, pickup: false, isManTurret: true);
            Assert.Equal(Bits(AbilityCellGenerator.Mannable), needs.Generators);
            Assert.False(needs.TurretTargets);

            needs = new AbilityCellNeeds();
            needs.Add(0, 0f, 0f, dual: false, pickup: false, isGear: true);
            Assert.Equal(Bits(AbilityCellGenerator.Gear), needs.Generators);

            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.Damage), 3f, 500f, dual: false, pickup: false, isTargetTurret: true);
            Assert.Equal(Bits(AbilityCellGenerator.Enemy, AbilityCellGenerator.Cluster), needs.Generators);
            Assert.True(needs.TurretTargets);
            Assert.Equal(3f, needs.AreaRadius);

            // A family the generators know nothing of falls back to the pawn's and the enemies' cells.
            needs = new AbilityCellNeeds();
            needs.Add(Effects(EffectFamily.HealOrTend), 2f, 0f, dual: false, pickup: false);
            Assert.Equal(Bits(AbilityCellGenerator.Self, AbilityCellGenerator.Enemy), needs.Generators);
            Assert.Equal(2f, needs.AreaRadius);
        }

        private static ushort Effects(params EffectFamily[] families) =>
            (ushort)families.Aggregate(0, (bits, family) => bits | EffectFamilies.Bit(family));

        private static ushort Bits(params AbilityCellGenerator[] generators) =>
            (ushort)generators.Aggregate(0, (bits, generator) => bits | AbilityCellGenerators.Bit(generator));
    }
}

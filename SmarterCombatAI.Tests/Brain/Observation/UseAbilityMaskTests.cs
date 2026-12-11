using System.Collections.Generic;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class UseAbilityMaskTests
    {
        [Fact]
        public void ADualRowAllowsTheSetHeldByTheMostTargetsTimesItsSizeAndEveryTargetHoldingIt()
        {
            uint[] allowed = new uint[64];
            allowed[3] = 0b1111u;     // four destinations, held whole only by itself: 1 * 4
            allowed[5] = 0b0011u;     // two, held by 3, 5, 7 and 9: 4 * 2
            allowed[7] = 0b0111u;     // three, held by 3 and 7: 2 * 3
            allowed[9] = 0b1011u;     // three, held by 3 and 9: 2 * 3
            bool[] targets = new bool[64];

            Assert.True(UseAbilityMask.ChooseDestinations(allowed, targets, out uint destinations));

            Assert.Equal(0b0011u, destinations);
            for (int slot = 0; slot < 64; slot++)
            {
                Assert.Equal(slot == 3 || slot == 5 || slot == 7 || slot == 9, targets[slot]);
            }

            // Every allowed pair is one the query accepted.
            for (int slot = 0; slot < 64; slot++)
            {
                if (targets[slot])
                {
                    Assert.Equal(destinations, allowed[slot] & destinations);
                }
            }
        }

        [Fact]
        public void TiesGoToTheEarlierSlotAndNoDestinationAllowsNothing()
        {
            uint[] allowed = new uint[64];
            allowed[40] = 0b01u;
            allowed[12] = 0b10u;
            bool[] targets = new bool[64];

            Assert.True(UseAbilityMask.ChooseDestinations(allowed, targets, out uint destinations));
            Assert.Equal(0b10u, destinations);
            Assert.True(targets[12]);
            Assert.False(targets[40]);

            Assert.False(UseAbilityMask.ChooseDestinations(new uint[64], targets, out destinations));
            Assert.Equal(0u, destinations);
            Assert.DoesNotContain(true, targets);
        }

        [Fact]
        public void RowsPutLegalUsesFirstThenTheAvailableThenTheRestAndKeepEight()
        {
            bool[] legal = { false, true, false, false, true, false, false, false, false, false, true };
            bool[] ready = { true, true, false, true, true, false, true, false, false, true, true };
            var order = new List<int>();

            UseAbilityMask.OrderRows(legal, ready, 8, order);

            Assert.Equal(new[] { 1, 4, 10, 0, 3, 6, 9, 2 }, order);
        }

        [Fact]
        public void LegalPriorityRowsRankAheadOfOrdinaryLegalRowsWhileIllegalPriorityRowsStayInTier()
        {
            bool[] legal = { true, true, false, true, false, true, true, true, true, true, true };
            bool[] ready = { true, true, true, true, false, true, true, true, true, true, true };
            bool[] priority = { false, false, true, false, true, false, false, false, false, true, true };
            var order = new List<int>();

            UseAbilityMask.OrderRows(legal, ready, priority, 8, order);

            Assert.Equal(new[] { 9, 10, 0, 1, 3, 5, 6, 7 }, order);
        }
    }
}

using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public class ActionSlotsTests
    {
        [Theory]
        [InlineData("schema_v2.json")]
        [InlineData("schema_v4.json")]
        public void ActionArgumentsPointAtTheSchemasRows(string schemaFile)
        {
            ActionLayout layout = TestData.Schema(schemaFile).Actions;

            Assert.True(ActionSlots.TryMove(layout, 5, out SlotRef cell));
            Assert.Equal(("candidate", 5), (cell.Family, cell.Row));
            Assert.False(ActionSlots.TryMove(layout, 32, out _));

            // Option 39 = target slot 19 (structure row 3) * 2 verb slots + verb slot 1 (melee).
            Assert.True(ActionSlots.TryAttack(layout, 39, out SlotRef target, out string verb));
            Assert.Equal(("structure", 3), (target.Family, target.Row));
            Assert.Equal("melee", verb);
            Assert.True(ActionSlots.TryAttack(layout, 0, out target, out verb));
            Assert.Equal(("enemy", 0), (target.Family, target.Row));
            Assert.Equal("primary", verb);
            Assert.True(ActionSlots.TryAttack(layout, 79, out target, out verb));
            Assert.Equal(("cell_target", 7), (target.Family, target.Row));
            Assert.False(ActionSlots.TryAttack(layout, 80, out _, out _));

            Assert.True(ActionSlots.TryUseTarget(layout, 0, out target));
            Assert.Equal(("self", 0), (target.Family, target.Row));
            Assert.True(ActionSlots.TryUseTarget(layout, 15, out target));
            Assert.Equal(("teammate", 14), (target.Family, target.Row));
            Assert.True(ActionSlots.TryUseTarget(layout, 16, out target));
            Assert.Equal(("enemy", 0), (target.Family, target.Row));
            Assert.True(ActionSlots.TryUseTarget(layout, 63, out target));
            Assert.Equal(("ability_cell", 31), (target.Family, target.Row));
            Assert.False(ActionSlots.TryUseTarget(layout, 64, out _));

            Assert.True(ActionSlots.TryUseDestination(layout, 7, out cell));
            Assert.Equal(("ability_cell", 7), (cell.Family, cell.Row));
            Assert.False(ActionSlots.TryUseDestination(layout, -1, out _));
        }
    }
}

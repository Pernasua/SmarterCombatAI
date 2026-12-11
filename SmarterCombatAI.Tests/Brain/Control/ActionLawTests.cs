using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public class ActionLawTests
    {
        private static readonly ActionLayout V2 = TestData.Schema("schema_v2.json").Actions;

        [Fact]
        public void KindsMapToTheSchemasNamesAndMaskFlags()
        {
            Assert.Equal(ActionKind.Continue, ActionKinds.FromIndex(V2, 0));
            Assert.Equal(ActionKind.UseAbility, ActionKinds.FromIndex(V2, 4));
            Assert.Equal(2, ActionKinds.MaskIndex(V2, ActionKind.Move));
            foreach (ActionKind kind in new[] { ActionKind.Continue, ActionKind.Idle, ActionKind.Move, ActionKind.Attack, ActionKind.UseAbility })
            {
                Assert.Equal(kind, ActionKinds.FromName(ActionKinds.Name(kind)));
            }
        }

        [Fact]
        public void NoNoiseKeepsTheChoice()
        {
            byte[] mask = LegalMask(moveRows: new[] { 0, 3 }, attackOptions: new[] { 5 });
            var chosen = new PolicyAction(ActionKind.UseAbility, 1, 0);

            Assert.Equal(chosen, ExecutionNoise.Apply(0f, mask, V2, new ScriptedRandom(), chosen));
            Assert.Equal(chosen, ExecutionNoise.Apply(0.5f, mask, V2, new ScriptedRandom().Chances(false), chosen));
        }

        [Fact]
        public void NoiseDrawsUniformlyOverContinueIdleMovesAndAttacksInOrder()
        {
            // Legal: Continue, Idle, Move rows 0 and 3, Attack option 5: five actions, never a use.
            byte[] mask = LegalMask(moveRows: new[] { 0, 3 }, attackOptions: new[] { 5 });
            var chosen = new PolicyAction(ActionKind.UseAbility, 1, 0);

            PolicyAction[] expected =
            {
                new PolicyAction(ActionKind.Continue),
                new PolicyAction(ActionKind.Idle),
                new PolicyAction(ActionKind.Move, 0),
                new PolicyAction(ActionKind.Move, 3),
                new PolicyAction(ActionKind.Attack, 5),
            };
            for (int pick = 0; pick < expected.Length; pick++)
            {
                var random = new ScriptedRandom().Chances(true).Ranges(pick);
                Assert.Equal(expected[pick], ExecutionNoise.Apply(0.25f, mask, V2, random, chosen));
                Assert.Equal((0, 5), random.RangeCalls[0]);
            }
        }

        [Fact]
        public void NoiseSkipsMaskedKinds()
        {
            // A stunned pawn: only Continue and Idle (rwsim mask.hpp).
            byte[] mask = new byte[V2.AbilityTarget2Offset + V2.AbilitySize * V2.AbilityTarget2Size];
            mask[ActionKinds.MaskIndex(V2, ActionKind.Continue)] = 1;
            mask[ActionKinds.MaskIndex(V2, ActionKind.Idle)] = 1;
            var random = new ScriptedRandom().Chances(true).Ranges(1);

            Assert.Equal(new PolicyAction(ActionKind.Idle),
                ExecutionNoise.Apply(1f, mask, V2, random, new PolicyAction(ActionKind.Continue)));
            Assert.Equal((0, 2), random.RangeCalls[0]);
        }

        [Fact]
        public void DisciplineRefusesAQuickSwitch()
        {
            Assert.False(Discipline.SwitchRefused(20, -1, 100));
            Assert.True(Discipline.SwitchRefused(20, 90, 109));
            Assert.False(Discipline.SwitchRefused(20, 90, 110));
            Assert.False(Discipline.SwitchRefused(0, 100, 100));
        }

        private static byte[] LegalMask(int[] moveRows, int[] attackOptions)
        {
            byte[] mask = new byte[V2.AbilityTarget2Offset + V2.AbilitySize * V2.AbilityTarget2Size];
            mask[ActionKinds.MaskIndex(V2, ActionKind.Continue)] = 1;
            mask[ActionKinds.MaskIndex(V2, ActionKind.Idle)] = 1;
            mask[ActionKinds.MaskIndex(V2, ActionKind.Move)] = (byte)(moveRows.Length > 0 ? 1 : 0);
            mask[ActionKinds.MaskIndex(V2, ActionKind.Attack)] = (byte)(attackOptions.Length > 0 ? 1 : 0);
            mask[ActionKinds.MaskIndex(V2, ActionKind.UseAbility)] = 1;
            foreach (int row in moveRows)
            {
                mask[V2.MoveOffset + row] = 1;
            }

            foreach (int option in attackOptions)
            {
                mask[V2.AttackOffset + option] = 1;
            }

            mask[V2.AbilityOffset + 1] = 1;
            mask[V2.AbilityTarget1Offset + 1 * V2.AbilityTarget1Size] = 1;
            return mask;
        }
    }
}

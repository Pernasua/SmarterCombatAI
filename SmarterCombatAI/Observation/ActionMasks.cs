using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Control;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The action mask's kind flags and its Move part (rwsim env/mask.cpp build_action_mask; the ability
    /// stage sets Use ability's flag as build_ability_rows does):
    /// <list type="bullet">
    /// <item>Continue is always legal; nothing else is for a dead, downed or unspawned pawn.</item>
    /// <item>Idle is legal for a pawn that can act; a stunned pawn may only Continue or Idle.</item>
    /// <item>Move within the pawn's duty and player area. The current cell is always legal.</item>
    /// <item>Attack when any attack option of the Attack part (<see cref="AttackMask"/>) is legal.</item>
    /// </list>
    /// </summary>
    public static class ActionMasks
    {
        /// <summary>A stunned pawn starts nothing (StunHandler.Stunned, the simulator's stunner).</summary>
        public static bool Stunned(Pawn pawn) => pawn.stances?.stunner != null && pawn.stances.stunner.Stunned;

        /// <summary>Writes the Continue, Idle, Move and Attack flags and the Move rows, after the Attack part.</summary>
        public static void Write(DecisionContext context, ObservationFrame frame)
        {
            byte[] mask = frame.ActionMask;
            ActionLayout layout = frame.Schema.Actions;
            mask[ActionKinds.MaskIndex(layout, ActionKind.Continue)] = 1;
            if (!context.CanAct)
            {
                return;
            }

            mask[ActionKinds.MaskIndex(layout, ActionKind.Idle)] = 1;
            if (Stunned(context.Pawn))
            {
                return;
            }

            DutyControl control = ControlTable.ForPawn(context.Pawn);
            bool anyMove = false;
            for (int row = 0; row < frame.Candidates.Count && row < layout.MoveSize; row++)
            {
                bool legal = row == 0 || control.AreaContains(frame.Candidates[row]);
                mask[layout.MoveOffset + row] = legal ? (byte)1 : (byte)0;
                anyMove |= legal;
            }

            mask[ActionKinds.MaskIndex(layout, ActionKind.Move)] = anyMove ? (byte)1 : (byte)0;
            byte anyAttack = 0;
            for (int i = 0; i < layout.AttackSize; i++)
            {
                anyAttack |= mask[layout.AttackOffset + i];
            }

            mask[ActionKinds.MaskIndex(layout, ActionKind.Attack)] = anyAttack != 0 ? (byte)1 : (byte)0;
        }
    }
}

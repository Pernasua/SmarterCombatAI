using System;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>
    /// The action law's kinds (rwsim env/mask.hpp ActionKind). A schema names them in its
    /// actions.kinds list ("continue", "idle", "move", "attack", "use_ability");
    /// <see cref="ActionKinds"/> maps between the two, so the mask offsets come from the schema's
    /// <see cref="ActionLayout"/>.
    /// </summary>
    public enum ActionKind : byte
    {
        Continue,
        Idle,
        Move,
        Attack,
        UseAbility,
    }

    /// <summary>The schema's names of the action kinds and their places in an action mask.</summary>
    public static class ActionKinds
    {
        public static string Name(ActionKind kind)
        {
            switch (kind)
            {
                case ActionKind.Continue: return "continue";
                case ActionKind.Idle: return "idle";
                case ActionKind.Move: return "move";
                case ActionKind.Attack: return "attack";
                case ActionKind.UseAbility: return "use_ability";
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }
        }

        public static ActionKind FromName(string name)
        {
            switch (name)
            {
                case "continue": return ActionKind.Continue;
                case "idle": return ActionKind.Idle;
                case "move": return ActionKind.Move;
                case "attack": return ActionKind.Attack;
                case "use_ability": return ActionKind.UseAbility;
                default: throw new ArgumentException("no action kind is named " + name, nameof(name));
            }
        }

        /// <summary>The kind of the layout's kind index (the action law's kind head output).</summary>
        public static ActionKind FromIndex(ActionLayout layout, int kindIndex) => FromName(layout.Kinds[kindIndex]);

        /// <summary>The kind's flag in an action mask of the layout.</summary>
        public static int MaskIndex(ActionLayout layout, ActionKind kind) => layout.KindOffset + layout.KindIndex(Name(kind));
    }

    /// <summary>
    /// One action as the network's action law gives it (rwsim's C ABI rwsim_action {kind, arg1,
    /// arg2, arg3}): the kind; for Move the candidate row; for Attack the attack option (target
    /// slot * verb slot count + verb slot, read through the schema's <see cref="ActionLayout"/>);
    /// for Use ability the ability row, its first target slot and its destination (an ability
    /// cell row, -1 for a row that takes none). Unused arguments are -1.
    /// </summary>
    public struct PolicyAction : IEquatable<PolicyAction>
    {
        public ActionKind Kind;
        public int Argument;
        public int Target;
        public int Destination;

        public PolicyAction(ActionKind kind, int argument = -1, int target = -1, int destination = -1)
        {
            Kind = kind;
            Argument = argument;
            Target = target;
            Destination = destination;
        }

        public bool Equals(PolicyAction other) =>
            Kind == other.Kind && Argument == other.Argument && Target == other.Target && Destination == other.Destination;

        public override bool Equals(object obj) => obj is PolicyAction other && Equals(other);

        public override int GetHashCode() => ((((int)Kind * 397) ^ Argument) * 397 ^ Target) * 397 ^ Destination;

        public override string ToString()
        {
            switch (Kind)
            {
                case ActionKind.Move:
                case ActionKind.Attack:
                    return ActionKinds.Name(Kind) + "(" + Argument + ")";
                case ActionKind.UseAbility:
                    return "use_ability(" + Argument + ", " + Target + ", " + Destination + ")";
                default:
                    return ActionKinds.Name(Kind);
            }
        }
    }
}

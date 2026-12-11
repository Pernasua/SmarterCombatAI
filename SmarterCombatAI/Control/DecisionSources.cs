using System;
using RimWorld;
using SmarterCombatAI.Replay;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using SmarterCombatAI.Interface;
using SmarterCombatAI.Settings;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    /// <summary>What a decision source reads for one pawn's decision.</summary>
    public sealed class DecideContext
    {
        public int Tick;
        public TierSettings Tier;
        public DutyControl Control;
        public BudgetMeter Meter;
        public IRandomSource Random;
    }

    /// <summary>What decides for the pawns the brain drives: the model, or the debug rule in tests.</summary>
    public interface IDecisionSource
    {
        string Name { get; }

        /// <summary>
        /// Whether the source times the pawns' combat drugs itself (a model whose schema lists drug
        /// rows). Otherwise the duty's combat-drug step keeps running for them.
        /// </summary>
        bool TakesDrugsItself { get; }

        /// <summary>A model's decisions pass the tier's execution noise and switch discipline; a rule's do not.</summary>
        bool IsPolicy { get; }

        /// <summary>Decides for the pawn now, adding its time to the context's meter.</summary>
        BrainDecision Decide(BrainPawnState state, DecideContext context);
    }

    /// <summary>
    /// The debug decision source, a test tool and never a fallback: it issues legal actions by a
    /// simple rule, as the simulator's scripted bots do. A pawn aiming at a target it may still
    /// attack, or attacking one it still can, keeps it (the bots' keeps_aiming: a new intent would
    /// throw the aim away). Otherwise, against the nearest standing enemy it attacks with the
    /// primary weapon when the weapon can hit from where the pawn stands (Verb.Available and
    /// Verb.CanHitTarget), else moves toward that enemy; a pawn without a ranged weapon attacks in
    /// melee when it can reach the enemy. With no enemy it continues. It takes no drugs itself, so
    /// the duty's combat-drug step keeps running for its pawns.
    /// </summary>
    public sealed class DebugRuleSource : IDecisionSource
    {
        public string Name => "debug rule";

        public bool TakesDrugsItself => false;

        public bool IsPolicy => false;

        public BrainDecision Decide(BrainPawnState state, DecideContext context)
        {
            long start = BudgetMeter.Now();
            BrainDecision decision = Rule(state, context.Control);
            context.Meter.AddSince(BudgetPart.Inputs, start);
            return decision;
        }

        private static BrainDecision Rule(BrainPawnState state, DutyControl control)
        {
            Pawn pawn = state.Pawn;
            if (pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                return BrainDecision.Continue();
            }

            if (pawn.stances.curStance is Stance_Warmup aim && aim.focusTarg.Thing is Pawn aimed && Standing(aimed, pawn))
            {
                return BrainDecision.Continue();
            }

            BrainIntent intent = state.Intent;
            if (intent.Kind == IntentKind.Attack && !state.IntentFailed && intent.Target.Thing is Pawn held && Standing(held, pawn)
                && StillAttackable(pawn, held, intent.Verb, control))
            {
                return BrainDecision.Continue();
            }

            Pawn enemy = CombatSense.NearestStandingEnemy(pawn);
            if (enemy == null)
            {
                return BrainDecision.Continue();
            }

            Verb primary = BrainVerbs.Primary(pawn);
            if (primary != null)
            {
                if (primary.Available() && primary.CanHitTarget(enemy))
                {
                    return BrainDecision.Attack(enemy, primary);
                }

                IntVec3 cell = MoveCellToward(pawn, enemy, control);
                return cell.IsValid && cell != pawn.Position ? BrainDecision.Move(cell) : BrainDecision.Continue();
            }

            Verb melee = BrainVerbs.Melee(pawn);
            if (melee != null && control.AreaContains(enemy.Position) && pawn.CanReach(enemy, PathEndMode.Touch, Danger.Deadly))
            {
                return BrainDecision.Attack(enemy, melee);
            }

            return BrainDecision.Continue();
        }

        private static bool Standing(Pawn target, Pawn pawn) => target.Spawned && !target.Dead && !target.Downed && target.HostileTo(pawn);

        private static bool StillAttackable(Pawn pawn, Pawn target, Verb verb, DutyControl control)
        {
            if (verb == null || !Actuator.HasVerb(pawn, verb))
            {
                return false;
            }

            if (verb.verbProps.IsMeleeAttack)
            {
                return control.AreaContains(target.Position) && pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly);
            }

            return verb.Available() && verb.CanHitTarget(target);
        }

        // A legal Move as the simulator's bots check one (move_target_legal): a standable cell free
        // of standing pawns, not reserved by another pawn, inside the allowed area and reachable;
        // the one nearest the pawn among the cells around the enemy.
        private static IntVec3 MoveCellToward(Pawn pawn, Pawn enemy, DutyControl control)
        {
            Map map = pawn.Map;
            IntVec3 best = IntVec3.Invalid;
            int bestSquared = int.MaxValue;
            int cells = GenRadial.NumCellsInRadius(4.9f);
            for (int i = 0; i < cells; i++)
            {
                IntVec3 cell = enemy.Position + GenRadial.RadialPattern[i];
                if (!cell.InBounds(map) || !cell.Standable(map) || !control.AreaContains(cell))
                {
                    continue;
                }

                int squared = (cell - pawn.Position).LengthHorizontalSquared;
                if (squared >= bestSquared || OccupiedByOther(cell, map, pawn))
                {
                    continue;
                }

                if (!map.pawnDestinationReservationManager.CanReserve(cell, pawn) || !pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
                {
                    continue;
                }

                best = cell;
                bestSquared = squared;
            }

            return best;
        }

        private static bool OccupiedByOther(IntVec3 cell, Map map, Pawn pawn)
        {
            foreach (Thing thing in cell.GetThingList(map))
            {
                if (thing is Pawn other && other != pawn)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Runs a trained actor over the live observation and resolves its action through the same frame.
    /// </summary>
    public sealed class ModelDecisionSource : IDecisionSource, IDisposable
    {
        private readonly ActorInference actor;
        private readonly ObservationBuilder observations;
        private readonly ScoredAction[] inspected = new ScoredAction[4];

        public ModelDecisionSource(ModelFolder model)
        {
            actor = new ActorInference(model);
            observations = new ObservationBuilder(model.Schema);
            TakesDrugsItself = ListsDrugRows(model.Schema);
            Name = "model " + model.Manifest.Name;
            DecidesStatus = Name + " decides.";
        }

        public string Name { get; }

        /// <summary>The director's status line while the model decides.</summary>
        public string DecidesStatus { get; }

        public bool TakesDrugsItself { get; }

        public bool IsPolicy => true;

        public string Failure { get; private set; }

        public BrainDecision Decide(BrainPawnState state, DecideContext context)
        {
            if (Failure != null)
            {
                return BrainDecision.Continue();
            }

            try
            {
                long start = BudgetMeter.Now();
                ObservationFrame observation = observations.Build(state.Pawn);
                context.Meter.AddSince(BudgetPart.Inputs, start);

                FrameBuffers buffers = observation.Buffers;
                start = BudgetMeter.Now();
                ActionSelection selection = context.Tier.Temperature > 1e-6f
                    ? ActionSelection.Sample(context.Tier.Temperature, context.Random)
                    : ActionSelection.Greedy;
                PolicyAction action;
                CombatInspection watcher = CombatInspection.Watching(state.Pawn);
                if (watcher != null)
                {
                    action = actor.DecideForInspection(buffers.Features, buffers.TokenMask, buffers.ActionMask, selection,
                        inspected, out int count);
                    watcher.ReadChoices(observation, inspected, count, context.Tick);
                }
                else
                {
                    action = actor.DecideForPlay(buffers.Features, buffers.TokenMask, buffers.ActionMask, selection);
                }
                context.Meter.AddSince(BudgetPart.Forward, start);
                ReplayHooks.RecordObservation(state, observations.Context, observation, action);

                PolicyAction noisy = ExecutionNoise.Apply(context.Tier.ExecutionNoise, buffers.ActionMask, observation.Schema.Actions,
                    context.Random, action);
                if (!ActionResolver.TryResolve(noisy, observation, out BrainDecision decision, out string error))
                {
                    throw new ObservationException(error);
                }

                return decision;
            }
            catch (Exception e)
            {
                Failure = "The brain stopped after a model decision failed: " + e.Message;
                throw;
            }
        }

        /// <summary>Runs dummy passes at load time so Mono JIT-compiles inference before the first combat tick.</summary>
        public void WarmUp()
        {
            FrameBuffers buffers = observations.Frame.Buffers;
            ActionLayout layout = observations.Schema.Actions;
            buffers.Clear();
            // Full pass warms NetworkMath and all encoder/attention/head routines, including v5 masked paths.
            buffers.TokenMask[observations.Schema.Family("candidate").MaskOffset] = 1;
            buffers.TokenMask[observations.Schema.Family("ability_cell").MaskOffset] = 1;
            buffers.ActionMask[ActionKinds.MaskIndex(layout, ActionKind.Continue)] = 1;
            actor.Decide(buffers.Features, buffers.TokenMask, buffers.ActionMask);
            // Fast-path passes warm each kind branch of DecideForPlay.
            actor.DecideForPlay(buffers.Features, buffers.TokenMask, buffers.ActionMask);
            buffers.Clear();
            buffers.ActionMask[ActionKinds.MaskIndex(layout, ActionKind.Move)] = 1;
            buffers.ActionMask[layout.MoveOffset] = 1;
            actor.DecideForPlay(buffers.Features, buffers.TokenMask, buffers.ActionMask);
            buffers.Clear();
            buffers.ActionMask[ActionKinds.MaskIndex(layout, ActionKind.Attack)] = 1;
            buffers.ActionMask[layout.AttackOffset] = 1;
            actor.DecideForPlay(buffers.Features, buffers.TokenMask, buffers.ActionMask);
            buffers.Clear();
            buffers.ActionMask[ActionKinds.MaskIndex(layout, ActionKind.UseAbility)] = 1;
            buffers.ActionMask[layout.AbilityOffset] = 1;
            buffers.ActionMask[layout.AbilityTarget1Offset] = 1;
            buffers.ActionMask[layout.AbilityTarget2Offset] = 1;
            actor.DecideForPlay(buffers.Features, buffers.TokenMask, buffers.ActionMask);
            buffers.Clear();
        }

        public void Dispose() => observations.Dispose();

        // A schema whose ability rows can be a carried combat drug (v2 onward: the is_drug field).
        private static bool ListsDrugRows(ObservationSchema schema)
        {
            return schema.TryGetFamily("ability", out SchemaFamily ability) && ability.Rows > 0 && ability.TryGetField("is_drug", out _);
        }
    }

    /// <summary>Turns the network's action into game targets through one decision's slot maps.</summary>
    public static class ActionResolver
    {
        public static bool TryResolve(PolicyAction action, IDecisionSlots slots, out BrainDecision decision, out string error)
        {
            ActionLayout layout = slots.Schema.Actions;
            decision = BrainDecision.Continue();
            error = null;
            switch (action.Kind)
            {
                case ActionKind.Continue:
                    break;
                case ActionKind.Idle:
                    decision = BrainDecision.Idle();
                    break;
                case ActionKind.Move:
                {
                    LocalTargetInfo cell = ActionSlots.TryMove(layout, action.Argument, out SlotRef row) ? slots.Target(row.Family, row.Row) : LocalTargetInfo.Invalid;
                    if (!cell.IsValid)
                    {
                        error = "move row " + action.Argument + " is empty";
                        return false;
                    }

                    decision = BrainDecision.Move(cell.Cell);
                    break;
                }

                case ActionKind.Attack:
                {
                    if (!ActionSlots.TryAttack(layout, action.Argument, out SlotRef row, out string verbSlot))
                    {
                        error = "attack option " + action.Argument + " is outside the schema";
                        return false;
                    }

                    LocalTargetInfo target = slots.Target(row.Family, row.Row);
                    Verb verb = slots.VerbOf(verbSlot);
                    if (!target.IsValid || verb == null)
                    {
                        error = "attack option " + action.Argument + " (" + row + ", " + verbSlot + ") is empty";
                        return false;
                    }

                    decision = BrainDecision.Attack(target, verb, CeAimModes.OfSlot(verbSlot));
                    break;
                }

                case ActionKind.UseAbility:
                {
                    if (!slots.TryGetUsable(action.Argument, out BrainUsable usable))
                    {
                        error = "ability row " + action.Argument + " is empty";
                        return false;
                    }

                    LocalTargetInfo target = ActionSlots.TryUseTarget(layout, action.Target, out SlotRef first)
                        ? slots.Target(first.Family, first.Row)
                        : LocalTargetInfo.Invalid;
                    if (!target.IsValid)
                    {
                        error = "ability target " + action.Target + " is empty";
                        return false;
                    }

                    LocalTargetInfo destination = LocalTargetInfo.Invalid;
                    if (action.Destination >= 0)
                    {
                        destination = ActionSlots.TryUseDestination(layout, action.Destination, out SlotRef second)
                            ? slots.Target(second.Family, second.Row)
                            : LocalTargetInfo.Invalid;
                        if (!destination.IsValid)
                        {
                            error = "ability destination " + action.Destination + " is empty";
                            return false;
                        }
                    }

                    decision = BrainDecision.Use(usable, target, destination);
                    break;
                }
            }

            decision.Action = action;
            return true;
        }
    }
}

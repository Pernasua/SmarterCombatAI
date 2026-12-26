using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>Turns changes in combat into requests for the pawn's next decision.</summary>
    internal sealed class DecisionEvents
    {
        private const float HazardNearCells = 3f;
        private readonly List<BrainPawnState> pathFailures = new();
        private readonly List<BlastWarning> warnings = new();

        internal void Clear()
        {
            pathFailures.Clear();
            warnings.Clear();
        }

        internal void PathFailed(BrainPawnState state, int tick)
        {
            state.Notify(DecisionEvent.PathFailed, tick);
            pathFailures.Add(state);
        }

        internal void AfterTick(List<BrainPawnState> controlled, int tick, UsableSet usables)
        {
            // A path can belong to a temporary job while the pawn still has a combat order.
            for (int i = 0; i < pathFailures.Count; i++)
            {
                BrainPawnState state = pathFailures[i];
                if (!state.Controlled)
                    continue;

                bool walking = state.IntentJobId >= 0 && Walks(state.Intent);
                if (walking || state.Intent.Kind == IntentKind.ManTurret)
                    Actuator.FailIntent(state);
            }

            pathFailures.Clear();
            for (int i = 0; i < controlled.Count; i++)
            {
                BrainPawnState state = controlled[i];
                Pawn pawn = state.Pawn;
                if (!pawn.Spawned)
                {
                    continue;
                }

                if (state.Intent.Kind == IntentKind.Attack && !state.IntentFailed && TargetGone(state.Intent.Target.Thing))
                {
                    Actuator.FailIntent(state);
                    state.Notify(DecisionEvent.TargetDown, tick);
                }

                RefreshManning(state, tick);

                if (state.GearJobId >= 0 && Actuator.CurrentOrQueued(pawn, state.GearJobId) == null)
                {
                    state.GearJobId = -1;
                    state.Notify(DecisionEvent.GearDone, tick);
                }

                if (state.IntentFailed && !state.FailureNoticed)
                {
                    state.FailureNoticed = true;
                    state.Notify(DecisionEvent.IntentFailed, tick);
                }

                int effects = CombatSense.EffectSignature(pawn);
                if (effects != state.EffectSignature)
                {
                    state.EffectSignature = effects;
                    state.Notify(DecisionEvent.EffectChanged, tick);
                }

                if (AbilityBecameReady(state, usables))
                {
                    state.Notify(DecisionEvent.AbilityReady, tick);
                }

                Pawn threat = pawn.mindState.meleeThreat;
                if (threat != null && threat.thingIDNumber != state.LastMeleeThreatId)
                {
                    state.LastMeleeThreatId = threat.thingIDNumber;
                    state.Notify(DecisionEvent.MeleeThreat, tick);
                }

                StepCarryOrder(state);
                ShelteredWork.RefreshPawn(state, tick);
                state.IntentJobId = Actuator.RunsIntentJob(pawn) ? pawn.CurJob.loadID : -1;
            }

            WatchExplosives(controlled, tick);
        }

        private static bool Walks(BrainIntent intent)
        {
            return intent.Kind == IntentKind.Move
                || (intent.Kind == IntentKind.Attack && intent.Verb != null && intent.Verb.verbProps.IsMeleeAttack);
        }

        private static bool TargetGone(Thing target)
        {
            if (target == null)
                return false;

            return target.Destroyed || !target.Spawned || (target is Pawn victim && (victim.Dead || victim.Downed));
        }

        // Gear and hediffs can reorder or replace abilities while another one is cooling down.
        private static bool AbilityBecameReady(BrainPawnState state, UsableSet usables)
        {
            List<Ability> abilities = state.Pawn.abilities?.AllAbilitiesForReading;
            if (abilities == null || abilities.Count == 0)
            {
                state.CoolingAbilities?.Clear();
                return false;
            }

            bool ready = false;
            if (state.CoolingAbilities != null)
            {
                foreach (Ability ability in state.CoolingAbilities)
                {
                    if (!ability.OnCooldown && abilities.Contains(ability) && Usables.IsCovered(ability.def, usables))
                    {
                        ready = true;
                        break;
                    }
                }

                state.CoolingAbilities.Clear();
            }

            foreach (Ability ability in abilities)
            {
                if (ability.OnCooldown)
                {
                    state.CoolingAbilities ??= new List<Ability>();
                    state.CoolingAbilities.Add(ability);
                }
            }

            return ready;
        }

        // Wait for the queued move to end before dropping the teammate at the destination.
        private static void StepCarryOrder(BrainPawnState state)
        {
            if (state.CarryTakee == null)
            {
                return;
            }

            Pawn pawn = state.Pawn;
            if (Actuator.CurrentOrQueued(pawn, state.CarryMoveJobId) != null)
            {
                return;
            }

            if (pawn.Position == state.CarryDestination && pawn.carryTracker?.CarriedThing == state.CarryTakee)
            {
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
            }

            state.CarryTakee = null;
            state.CarryDestination = IntVec3.Invalid;
            state.CarryMoveJobId = -1;
        }

        private static void LoseTurret(BrainPawnState state, int tick)
        {
            Actuator.SetIntent(state, BrainIntent.Idle(), tick);
            state.Notify(DecisionEvent.TurretLost, tick);
            state.MountId = -1;
        }

        private static void RefreshManning(BrainPawnState state, int tick)
        {
            if (state.Intent.Kind != IntentKind.ManTurret)
            {
                state.MountId = -1;
                return;
            }

            Pawn pawn = state.Pawn;
            Building_Turret turret = state.Intent.Target.Thing as Building_Turret;
            if (turret == null || turret.Destroyed || !turret.Spawned)
            {
                LoseTurret(state, tick);
                return;
            }

            bool reloading = MountOrders.TurretCrewReloading(pawn, turret);
            if (turret.LastAttackTargetTick == tick)
            {
                state.Notify(DecisionEvent.TurretFired, tick);
            }

            if (state.IntentFailed || !MountOrders.CanCrewTurret(pawn, turret)
                || (!reloading && !MountOrders.TurretHasSupply(pawn, turret)))
            {
                LoseTurret(state, tick);
                return;
            }

            bool sameMount = state.MountId == turret.thingIDNumber;
            bool threatened = MountOrders.TurretCrewThreatened(pawn, turret);
            if (reloading && (!sameMount || !state.MountReloading))
            {
                state.Notify(DecisionEvent.TurretReloading, tick);
            }

            if (threatened && (!sameMount || !state.MountThreatened))
            {
                state.Notify(DecisionEvent.TurretThreat, tick);
            }

            if (sameMount && turret.HitPoints < state.MountHp)
            {
                state.Notify(DecisionEvent.TurretDamaged, tick);
            }

            state.MountId = turret.thingIDNumber;
            state.MountHp = turret.HitPoints;
            state.MountReloading = reloading;
            state.MountThreatened = threatened;
        }

        internal static void NotifyFire(List<BrainPawnState> controlled, Thing fire, int tick)
        {
            foreach (BrainPawnState state in controlled)
            {
                Pawn pawn = state.Pawn;
                if (pawn.Map == fire.Map && pawn.Position.InHorDistOf(fire.Position, HazardNearCells))
                    state.Notify(DecisionEvent.Hazard, tick);
            }
        }

        // A stopped wick may be lit again before the next tick on the very same stack.
        internal void BeginBlastWarning(Thing exploder) => WarningFor(exploder).Notified.Clear();

        internal void NotifyExploder(BrainPawnState state, Thing exploder, int tick)
        {
            WarningFor(exploder).Notify(state, tick);
        }

        private BlastWarning WarningFor(Thing exploder)
        {
            foreach (BlastWarning warning in warnings)
            {
                if (warning.Exploder == exploder)
                    return warning;
            }

            var added = new BlastWarning(exploder);
            warnings.Add(added);
            return added;
        }

        private void WatchExplosives(List<BrainPawnState> controlled, int tick)
        {
            for (int i = warnings.Count - 1; i >= 0; i--)
            {
                BlastWarning warning = warnings[i];
                Thing exploder = warning.Exploder;
                CompExplosive fuse = warning.Fuse;
                if (!exploder.Spawned || exploder.Destroyed || (fuse != null && !fuse.wickStarted))
                {
                    warnings.RemoveAt(i);
                    continue;
                }

                float radius = fuse?.ExplosiveRadius() ?? exploder.def.projectile?.explosionRadius ?? 0f;
                foreach (BrainPawnState state in controlled)
                {
                    Pawn pawn = state.Pawn;
                    if (pawn.Map == exploder.Map && pawn.Position.InHorDistOf(exploder.Position, radius + HazardNearCells))
                        warning.Notify(state, tick);
                }
            }
        }

        private sealed class BlastWarning
        {
            internal readonly Thing Exploder;
            internal readonly CompExplosive Fuse;
            internal readonly HashSet<BrainPawnState> Notified = new();

            internal BlastWarning(Thing exploder)
            {
                Exploder = exploder;
                // Delayed projectiles have their own detonation timer.
                if (exploder is not Projectile)
                    Fuse = exploder.TryGetComp<CompExplosive>();
            }

            internal void Notify(BrainPawnState state, int tick)
            {
                if (state != null && state.Controlled && Notified.Add(state))
                    state.Notify(DecisionEvent.Hazard, tick);
            }
        }
    }
}

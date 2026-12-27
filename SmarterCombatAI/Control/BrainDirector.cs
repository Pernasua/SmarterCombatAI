using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Demos;
using SmarterCombatAI.Interface;
using SmarterCombatAI.Observation;
using SmarterCombatAI.Replay;
using SmarterCombatAI.Settings;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SmarterCombatAI.Control
{
    /// <summary>Tracks pawn control, delivers combat events and schedules decisions after each game tick.</summary>
    public sealed class BrainDirector : GameComponent
    {
        /// <summary>How often a pawn's coverage is checked again (ticks).</summary>
        public const int CoverageRecheckTicks = 60;

        private const int TierRecheckTicks = 60;
        private const int MaxFailedTicks = 3;
        private const int DecisionRetryDelay = 5 * GenTicks.TicksPerRealSecond;

        // Jumping pawns retain control between takeoff and landing.
        internal static readonly HashSet<Pawn> Flying = new HashSet<Pawn>();

        private static BrainDirector instance;
        private static int tierVersion;

        /// <summary>The driven pawns, for the hot paths' early exits.</summary>
        internal static int ControlledCount;

        private readonly List<Pawn> scan = new List<Pawn>();
        private TierChoice lastEnemyTier;
        private TierChoice lastPlayerTier;
        private int lastFloorTicks = -1;
        private bool lastScaleHuman;
        private float lastThreatScale = float.NaN;
        private readonly List<BrainPawnState> controlled = new List<BrainPawnState>();
        private readonly DecisionEvents events = new();
        private readonly DecisionScheduler scheduler = new DecisionScheduler();
        private readonly DebugRuleSource debugRule = new DebugRuleSource();
        private string sourceStatus = "";
        private int failedTicks;
        private readonly FailureStreak tickFailures = new();
        private IDecisionSource pausedSource;
        private string pauseReason;

        public BrainDirector(Game game)
        {
            if (instance != null)
            {
                ModelHost.Source?.ResetObservations();
            }
            instance = this;
            ControlledCount = 0;
            Flying.Clear();
            CeDetector.Api?.ClearVerbCache();
            MapGeometryMirror.ResetStaticCache();
            PawnArmor.Clear();
            Targets.ClearStaticCache();
            ShelteredWork.ResetStaticCache();
            tierVersion++;
        }

        public static BrainDirector Instance => instance;

        public override void LoadedGame()
        {
            // RimWorld saves the queue, but combat intents are rebuilt after loading.
            foreach (Map map in Find.Maps)
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    Actuator.DiscardSuspendedIntents(pawn);
        }

        /// <summary>A decision source that replaces the configured one, for the in-game tests; null lets the settings choose.</summary>
        public static IDecisionSource SourceOverride { get; set; }

        public static bool SourceTakesDrugsItself => instance?.Source?.TakesDrugsItself ?? true;

        public BudgetMeter Meter => scheduler.Meter;

        public IReadOnlyList<BrainPawnState> ControlledPawns => controlled;

        /// <summary>What decides now, or why nothing does.</summary>
        public string SourceStatus => sourceStatus;

        public IDecisionSource Source => scheduler.Source;

        /// <summary>The hook's condition: the director drives the pawn, the control table still gives it to the brain, and no player order runs.</summary>
        public static bool DrivesNow(Pawn pawn)
        {
            if (ControlledCount == 0 || instance?.Source == null)
            {
                return false;
            }

            BrainPawnState state = BrainControl.StateOf(pawn);
            return state != null && state.Controlled && ControlTable.ForPawn(pawn).Controlled && !Actuator.PlayerOrderActive(pawn);
        }

        /// <summary>Whether the pawn waits under an Idle intent, which starts no attack.</summary>
        public static bool HoldsIdle(Pawn pawn)
        {
            if (ControlledCount == 0)
            {
                return false;
            }

            BrainPawnState state = BrainControl.StateOf(pawn);
            return state != null && state.Controlled && state.Intent.Kind == IntentKind.Idle;
        }

        /// <summary>
        /// Whether a brain-driven crew owns forced targeting on this turret (so non-player factions
        /// driven by SCA retain their forcedTarget through Building_TurretGun / Building_TurretGunCE Tick).
        /// </summary>
        public static bool ControlsTurretCrew(Building_Turret turret)
        {
            if (ControlledCount == 0 || turret == null)
            {
                return false;
            }

            Pawn crew = MountOrders.ManningPawn(turret);
            if (crew == null || !DrivesNow(crew))
            {
                return false;
            }

            BrainIntent intent = BrainControl.Intent(crew);
            return intent.Kind == IntentKind.ManTurret && intent.Target.Thing == turret;
        }

        /// <summary>An event reaches a driven pawn after its tier's reaction ticks.</summary>
        public static void NotifyEvent(Pawn pawn, DecisionEvent decisionEvent)
        {
            if (ControlledCount == 0 || pawn == null)
            {
                return;
            }

            BrainPawnState state = BrainControl.StateOf(pawn);
            if (state != null && state.Controlled)
            {
                state.Notify(decisionEvent, Find.TickManager.TicksGame);
            }
        }

        /// <summary>A driven pawn's path failed: the event, and the intent fails after the tick if it walks.</summary>
        public static void NotifyPathFailed(Pawn pawn)
        {
            if (ControlledCount == 0 || instance == null)
            {
                return;
            }

            BrainPawnState state = BrainControl.StateOf(pawn);
            if (state != null && state.Controlled)
            {
                instance.events.PathFailed(state, Find.TickManager.TicksGame);
            }
        }

        /// <summary>A pawn entered or is leaving a map: an event for every driven pawn there hostile to it.</summary>
        public static void NotifyEnemiesOf(Pawn pawn, Map map, DecisionEvent decisionEvent)
        {
            if (ControlledCount == 0 || instance == null || map == null || Flying.Contains(pawn))
            {
                return;
            }

            int tick = Find.TickManager.TicksGame;
            List<BrainPawnState> driven = instance.controlled;
            for (int i = 0; i < driven.Count; i++)
            {
                Pawn other = driven[i].Pawn;
                if (other != pawn && other.Map == map && other.HostileTo(pawn))
                {
                    driven[i].Notify(decisionEvent, tick);
                }
            }
        }

        /// <summary>A Lord moved to another toil: its squad's plan changed.</summary>
        public static void NotifyPlanChanged(Lord lord)
        {
            if (ControlledCount == 0)
            {
                return;
            }

            List<Pawn> owned = lord.ownedPawns;
            for (int i = 0; i < owned.Count; i++)
            {
                NotifyEvent(owned[i], DecisionEvent.PlanChanged);
            }
        }

        internal static void BeginBlastWarning(Thing exploder)
        {
            if (ControlledCount > 0 && instance != null && exploder != null)
                instance.events.BeginBlastWarning(exploder);
        }

        /// <summary>Warn the pawn now and watch for others approaching the blast.</summary>
        public static void NotifyExploder(Pawn pawn, Thing exploder)
        {
            if (ControlledCount > 0 && instance != null && exploder != null)
                instance.events.NotifyExploder(BrainControl.StateOf(pawn), exploder, Find.TickManager.TicksGame);
        }

        /// <summary>Warn nearby pawns when a fire starts.</summary>
        public static void NotifyFire(Thing fire)
        {
            if (ControlledCount > 0 && instance != null)
                DecisionEvents.NotifyFire(instance.controlled, fire, Find.TickManager.TicksGame);
        }

        /// <summary>Applies a settings change at once: turning the brain off hands every pawn back now.</summary>
        public static void ApplySettingsNow()
        {
            if (instance == null || Current.ProgramState != ProgramState.Playing)
            {
                return;
            }

            BrainSettings settings = BrainControl.Settings;
            IDecisionSource next = instance.ResolveSource(settings, out instance.sourceStatus);
            if (next == null || next != instance.Source)
            {
                instance.ReleaseAll(next == null ? "the brain stopped: " + instance.sourceStatus : "the decision source changed");
            }

            instance.scheduler.Source = next;
            tierVersion++;
            if (next != null)
            {
                instance.ApplyColonistSettings(settings);
            }
        }

        private void ApplyColonistSettings(BrainSettings settings)
        {
            for (int i = controlled.Count - 1; i >= 0; i--)
            {
                BrainPawnState state = controlled[i];
                if (ControlTable.SeatOf(state.Pawn) != Seat.Colonist)
                {
                    continue;
                }

                if (!settings.SeatColonists && DemoMatch.Active == null)
                {
                    Release(state, "colonist control disabled");
                }
                else if (!settings.ColonistsAutoEquip && state.GearJobId >= 0)
                {
                    GearOrders.EndOrderedJob(state);
                    state.GearJobId = -1;
                    state.Notify(DecisionEvent.GearDone, Find.TickManager.TicksGame);
                }
            }
        }

        // Player controls can change while paused, before the next control refresh.
        internal void ReleaseColonist(Pawn pawn, string reason)
        {
            BrainPawnState state = BrainControl.StateOf(pawn);
            if (state?.Controlled == true && ControlTable.SeatOf(pawn) == Seat.Colonist)
            {
                Release(state, reason);
            }
        }

        public override void GameComponentTick()
        {
            BrainSettings settings = BrainControl.Settings;
            IDecisionSource next = ResolveSource(settings, out sourceStatus);
            if (next != Source && controlled.Count > 0)
            {
                ReleaseAll(next == null ? "the brain stopped: " + sourceStatus : "the decision source changed");
            }

            scheduler.Source = next;
            if (Source == null)
            {
                return;
            }

            int tick = Find.TickManager.TicksGame;
            Meter.BeginTick(tick);
            long start = BudgetMeter.Now();
            bool deciding = false;
            ReplayHooks.BeginAfterPawns();
            try
            {
                RefreshControl(settings, tick);
                UsableSet usables = Source is ModelDecisionSource model ? model.UsableSet : UsableSet.V4;
                events.AfterTick(controlled, tick, usables);
                Meter.AddSince(BudgetPart.Control, start);

                deciding = true;
                scheduler.Run(tick, controlled);
                tickFailures.Reset();
                failedTicks = 0;
            }
            catch (Exception e)
            {
                string stage = deciding ? "decisions" : "control";
                if (tickFailures.First(stage, e))
                    Log.Error($"[SmarterCombatAI] The {stage} step failed: {e}");
                if (++failedTicks >= MaxFailedTicks)
                    PauseControl();
            }
            finally
            {
                ReplayHooks.EndAfterPawns();
                Meter.EndTick();
            }
        }

        private void PauseControl()
        {
            pausedSource = Source;
            pauseReason = "SCAModelFailed".Translate();
            sourceStatus = pauseReason;
            scheduler.Source = null;
            ReleaseAll(pauseReason);
            Messages.Message(pauseReason, MessageTypeDefOf.NegativeEvent);
        }

        internal string FailureFor(IDecisionSource candidate) => candidate == pausedSource ? pauseReason : null;

        // Called on the game thread, including when collecting an error from a worker.
        internal void DecisionFailed(BrainPawnState state, string stage, Exception error)
        {
            state.RetryDecisionAt = Find.TickManager.TicksGame + DecisionRetryDelay;
            if (state.Failures.First(stage, error))
                Log.Error($"[SmarterCombatAI] Failed to {stage} for {state.Pawn}: {error}");
            BrainTrace.Simple(TraceKind.Error, state.Pawn, stage, note: error.Message);
            if (state.Controlled)
                Release(state, "decision failed");
        }

        public override void GameComponentOnGUI()
        {
            if (SmarterCombatAIMod.Settings.BudgetReadout && Event.current.type == EventType.Repaint)
            {
                BudgetReadout.Draw(this);
            }
        }

        /// <summary>Hands every driven pawn back to the vanilla AI.</summary>
        public void ReleaseAll(string reason)
        {
            scheduler.CancelPending();
            for (int i = controlled.Count - 1; i >= 0; i--)
            {
                Release(controlled[i], reason);
            }

            events.Clear();
        }

        private IDecisionSource ResolveSource(BrainSettings settings, out string status)
        {
            if (!settings.Enabled)
            {
                status = "SCABrainOff".Translate();
                return null;
            }

            IDecisionSource candidate = SourceOverride;
            if (candidate != null)
            {
                status = "SCATestSourceActive".Translate(candidate.Name);
            }
            else if (settings.DebugDecisionSource && Prefs.DevMode)
            {
                candidate = debugRule;
                status = "SCADebugRuleActive".Translate();
            }
            else
            {
                candidate = ModelHost.Source;
                status = ModelHost.Source?.DecidesStatus ?? ModelHost.Status;
            }

            if (candidate != null && candidate == pausedSource)
            {
                status = pauseReason;
                return null;
            }

            if (candidate != Source)
            {
                failedTicks = 0;
                pausedSource = null;
                pauseReason = null;
            }
            return candidate;
        }

        private void RefreshControl(BrainSettings settings, int tick)
        {
            float threatScale = Find.Storyteller?.difficulty?.threatScale ?? 1f;
            if (lastEnemyTier != settings.EnemyTier
                || lastPlayerTier != settings.PlayerSideTier
                || lastFloorTicks != settings.DecisionFloorTicks
                || lastScaleHuman != settings.ScaleHumanSkillWithStats
                || lastThreatScale != threatScale)
            {
                lastEnemyTier = settings.EnemyTier;
                lastPlayerTier = settings.PlayerSideTier;
                lastFloorTicks = settings.DecisionFloorTicks;
                lastScaleHuman = settings.ScaleHumanSkillWithStats;
                lastThreatScale = threatScale;
                tierVersion++;
            }

            List<Map> maps = Find.Maps;
            for (int m = 0; m < maps.Count; m++)
            {
                CombatMap combat = maps[m].GetComponent<CombatMap>();
                scan.Clear();
                // Taking or releasing pawns can change the live collection.
                IReadOnlyList<Pawn> pawns = maps[m].mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    if (Coverage.TrackedRace(pawns[i].def))
                    {
                        scan.Add(pawns[i]);
                    }
                }
                for (int i = 0; i < scan.Count; i++)
                {
                    Refresh(scan[i], combat, settings, tick);
                }
            }
            scan.Clear();

            for (int i = controlled.Count - 1; i >= 0; i--)
            {
                BrainPawnState state = controlled[i];
                Pawn pawn = state.Pawn;
                if (state.SeenTick != tick && (!Flying.Contains(pawn) || pawn.Dead || pawn.Destroyed))
                {
                    Flying.Remove(pawn);
                    Release(state, "left the map");
                }
            }
        }

        private void Refresh(Pawn pawn, CombatMap combat, BrainSettings settings, int tick)
        {
            CompBrainPawn comp = pawn?.GetComp<CompBrainPawn>();
            if (comp == null)
            {
                return;
            }

            BrainPawnState state = comp.State;
            state.SeenTick = tick;
            if (tick < state.RetryDecisionAt)
                return;

            bool wants = Wants(pawn, comp, state, combat, settings, tick, out string reason);
            if (wants && !state.Controlled)
            {
                Take(state);
            }
            else if (!wants && state.Controlled)
            {
                Release(state, reason);
            }
            else if (state.Controlled)
            {
                Actuator.DiscardSuspendedIntents(pawn);
                if (state.TierVersion != tierVersion || tick < state.TierTick || tick - state.TierTick >= TierRecheckTicks)
                {
                    state.Tier = BrainControl.Tier(pawn, state.Tier);
                    state.TierTick = tick;
                    state.TierVersion = tierVersion;
                }
            }
        }

        private static bool Wants(Pawn pawn, CompBrainPawn comp, BrainPawnState state, CombatMap combat,
            BrainSettings settings, int tick, out string reason)
        {
            Seat seat = ControlTable.SeatOf(pawn);
            bool enabled = DemoMatch.Active?.Controls(pawn) ?? ControlTable.SeatEnabled(seat, settings);
            if (!enabled || (seat == Seat.Colonist && !comp.OptIn))
            {
                reason = "its seat is off";
                state.CombatReason = CombatReason.None;
                return false;
            }

            if (pawn.Dead || pawn.Downed)
            {
                reason = "it is down";
                state.CombatReason = CombatReason.None;
                return false;
            }

            CompCanBeDormant dormant = pawn.TryGetComp<CompCanBeDormant>();
            if (dormant != null && !dormant.Awake)
            {
                reason = "it is dormant";
                state.CombatReason = CombatReason.None;
                return false;
            }

            if (!ThinkNode_ConditionalBrainControlled.Supports(pawn.thinker?.MainThinkTree))
            {
                reason = "its job tree has no combat hook";
                state.CombatReason = CombatReason.None;
                return false;
            }

            DutyControl control = ControlTable.ForPawn(pawn);
            if (!control.Controlled)
            {
                reason = "its current state or duty stays with RimWorld";
                state.CombatReason = CombatReason.None;
                return false;
            }

            if (seat == Seat.Colonist && pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                reason = "it is incapable of violence";
                state.CombatReason = CombatReason.None;
                return false;
            }

            if (pawn.Drafted && pawn.Faction.IsPlayer)
            {
                state.CombatReason = CombatReason.None;
                reason = "paused while drafted";
                return false;
            }

            bool useLocalGate = control.EngagementMode != LocalEngagementMode.None
                && DemoMatch.Active == null;
            state.CombatReason = combat.Engagement(pawn, control, tick, settings, useLocalGate);
            if (state.CombatReason == CombatReason.None)
            {
                reason = useLocalGate ? "waiting for local engagement" : "it left combat";
                return false;
            }

            if (!Covered(pawn, state, tick))
            {
                reason = "its " + state.CoverageGap + " is outside what the brain trained on";
                return false;
            }

            Pawn uncovered = combat.FindFightGap(pawn, tick, settings);
            if (uncovered != null)
            {
                combat.ReportFightGap(pawn, uncovered, tick);
                reason = "its fight has the " + (uncovered.HostileTo(pawn.Faction) ? "enemy " : "ally ") + uncovered.LabelShort + " ("
                         + Coverage.CachedGapOf(uncovered, tick, CoverageRecheckTicks) + "), outside what the brain trained on";
                return false;
            }

            reason = null;
            return true;
        }

        private static bool Covered(Pawn pawn, BrainPawnState state, int tick)
        {
            string gap = Coverage.CachedGapOf(pawn, tick, CoverageRecheckTicks);
            if (gap.Length == 0)
            {
                return true;
            }

            if (state.LoggedGap != state.CoverageGap)
            {
                state.LoggedGap = state.CoverageGap;
                Log.Message("[SmarterCombatAI] " + pawn.LabelShort + " (" + pawn.thingIDNumber + ") stays with the vanilla AI: its "
                            + state.CoverageGap + " is outside what the brain trained on.");
                BrainTrace.Simple(TraceKind.Fallback, pawn, state.CoverageGap);
            }

            return false;
        }

        private void Take(BrainPawnState state)
        {
            Pawn pawn = state.Pawn;
            state.Controlled = true;
            ControlledCount++;
            controlled.Add(state);
            state.ClearIntent();
            state.Clock.Reset();
            state.Tier = BrainControl.Tier(pawn);
            state.TierTick = Find.TickManager?.TicksGame ?? 0;
            state.TierVersion = tierVersion;
            state.TeamKey = pawn.Faction?.loadID ?? -1;
            state.EffectSignature = CombatSense.EffectSignature(pawn);
            state.LastMeleeThreatId = pawn.mindState.meleeThreat?.thingIDNumber ?? -1;
            BrainTrace.Simple(TraceKind.Take, pawn, state.CombatReason.ToString());

            // Check before ending a job. A secure research bench, meal or bed stays in use.
            if (pawn.Faction.IsPlayer && !pawn.Drafted && ShelteredWork.ShouldYield(pawn))
                return;

            if (pawn.jobs != null && !Actuator.RunsInsertJob(pawn) && !Actuator.PlayerOrderActive(pawn))
            {
                if (pawn.Faction.IsPlayer && !pawn.Drafted)
                {
                    pawn.jobs.ClearQueuedJobs(canReturnToPool: true);
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                }
                else
                {
                    pawn.jobs.CheckForJobOverride();
                }
            }
        }

        private void Release(BrainPawnState state, string reason)
        {
            Pawn pawn = state.Pawn;
            state.Controlled = false;
            state.PendingDecision = null;
            ControlledCount--;
            controlled.Remove(state);
            bool intentJob = Actuator.RunsIntentJob(pawn);
            Actuator.DiscardSuspendedIntents(pawn);
            Building_Turret mannedTurret = state.Intent.Kind == IntentKind.ManTurret
                ? state.Intent.Target.Thing as Building_Turret
                : null;
            if (state.CarryTakee != null && pawn.carryTracker?.CarriedThing == state.CarryTakee)
            {
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
            }

            ShelteredWork.Exit(state, interruptJob: false);
            state.ClearIntent();
            state.CoolingAbilities?.Clear();
            state.Clock.DropEvents();
            BrainTrace.Simple(TraceKind.Release, pawn, reason ?? "");

            if (mannedTurret != null)
            {
                Actuator.EndManning(pawn, mannedTurret);
            }

            // The vanilla AI starts its own job at once; any other job (a player order, a melee
            // reaction, a drug) runs on under the vanilla AI.
            if (intentJob && pawn.Spawned && !pawn.Dead && pawn.jobs != null)
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }
    }
}

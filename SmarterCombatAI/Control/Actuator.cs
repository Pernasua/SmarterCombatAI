using SmarterCombatAI.Observation;
using SmarterCombatAI.Replay;
using RimWorld;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// Stores each pawn's intent for <see cref="JobGiver_BrainIntent"/>. When that intent
    /// changes, RimWorld cancels the old job's warmup but lets bursts and cooldowns finish.
    /// </summary>
    public static class Actuator
    {
        /// <summary>Every intent job's expiry (rwsim kIntentJobExpiryTicks).</summary>
        public const int IntentJobExpiryTicks = 30;

        /// <summary>The wait an Idle intent, a failed intent or a pawn without an intent holds.</summary>
        public static Job HoldJob() => JobMaker.MakeJob(JobDefOf.Wait_Combat, IntentJobExpiryTicks, checkOverrideOnExpiry: true);

        /// <summary>JobGiver_AIFightEnemy's Goto to its cast position, with the job's defaults: jog, no pawn collision, no bashing.</summary>
        public static Job MoveJob(IntVec3 cell) => JobMaker.MakeJob(JobDefOf.Goto, cell, IntentJobExpiryTicks, checkOverrideOnExpiry: true);

        // A pooled job can be reused, but its load ID changes each time.
        internal static Job CurrentOrQueued(Pawn pawn, int loadId)
        {
            Pawn_JobTracker jobs = pawn.jobs;
            if (loadId < 0 || jobs == null)
                return null;

            if (jobs.curJob?.loadID == loadId)
                return jobs.curJob;

            JobQueue queue = jobs.jobQueue;
            for (int i = 0; i < queue.Count; i++)
            {
                Job job = queue[i].job;
                if (job.loadID == loadId)
                    return job;
            }

            return null;
        }

        /// <summary>Whether the pawn runs a job the brain's intent gave.</summary>
        public static bool RunsIntentJob(Pawn pawn) => pawn.CurJob != null && pawn.CurJob.jobGiver is JobGiver_BrainIntent;

        // CE reloads can suspend an attack. Our think node will issue the current intent
        // again, so a queued copy can only replay an old order. Turret reloads need their seat.
        internal static void DiscardSuspendedIntents(Pawn pawn)
        {
            Pawn_JobTracker jobs = pawn.jobs;
            if (jobs == null)
                return;

            JobQueue queue = jobs.jobQueue;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                Job job = queue[i].job;
                if (job.jobGiver is JobGiver_BrainIntent && !job.playerForced && job.def != JobDefOf.ManTurret)
                    jobs.EndCurrentOrQueuedJob(job, JobCondition.InterruptForced);
            }
        }

        /// <summary>
        /// Whether the pawn runs a job the brain keeps when it takes the pawn (rwsim runs_insert_job):
        /// its intent's, or a combat-drug step's Ingest, the brain's or the duty's own. The Lord's
        /// think tree runs deep copies of each duty's tree (ThinkNode_Duty), so the step is known by
        /// its type. The Ingest's first toil has the dose in the hands, and a re-think would end the
        /// job and drop it.
        /// </summary>
        public static bool RunsInsertJob(Pawn pawn)
        {
            Job job = pawn.CurJob;
            if (job == null)
            {
                return false;
            }

            if (job.jobGiver is JobGiver_BrainIntent || job.jobGiver is JobGiver_TakeCombatEnhancingDrug)
            {
                return true;
            }

            BrainIntent intent = BrainControl.Intent(pawn);
            return intent.Kind == IntentKind.ManTurret && MountOrders.IsTurretCrewJob(job, intent.Target.Thing);
        }

        /// <summary>
        /// Releases a pawn from a manned turret (rwsim external_control.cpp end_manning): removes any
        /// suspended ManTurret/ReloadTurret jobs from the queue BEFORE ending the current turret job
        /// so the job tracker does not immediately resume the suspended seat, and clears the forced target.
        /// </summary>
        public static void EndManning(Pawn pawn, Building_Turret turret)
        {
            if (pawn == null || turret == null)
            {
                return;
            }

            Pawn_JobTracker jobs = pawn.jobs;
            if (jobs?.jobQueue != null)
            {
                for (int i = jobs.jobQueue.Count - 1; i >= 0; i--)
                {
                    Job queued = jobs.jobQueue[i].job;
                    if (MountOrders.IsTurretCrewJob(queued, turret))
                    {
                        jobs.EndCurrentOrQueuedJob(queued, JobCondition.InterruptForced);
                    }
                }
            }

            if (MountOrders.LastManPawn(turret) == pawn)
            {
                if (turret.Spawned && !turret.Destroyed)
                {
                    turret.OrderAttack(LocalTargetInfo.Invalid);
                }

                MountOrders.ClearManningPawn(turret, pawn);
            }

            if (jobs != null && MountOrders.IsTurretCrewJob(pawn.CurJob, turret))
            {
                jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
            }
        }

        /// <summary>
        /// A player order, current or queued: the hook yields to it, and the intent resumes after it.
        /// The job with <paramref name="exceptLoadId"/> (the brain's own gear order) does not count.
        /// </summary>
        public static bool PlayerOrderActive(Pawn pawn, int exceptLoadId = -1)
        {
            Pawn_JobTracker jobs = pawn.jobs;
            if (jobs == null)
            {
                return false;
            }

            if (jobs.curJob != null && jobs.curJob.playerForced && jobs.curJob.loadID != exceptLoadId)
            {
                return true;
            }

            JobQueue queue = jobs.jobQueue;
            for (int i = 0; i < queue.Count; i++)
            {
                Job job = queue[i].job;
                if (!job.playerForced || job.loadID == exceptLoadId)
                    continue;

                // NPC orders can outlive their targets while another job takes priority.
                if (pawn.Faction != Faction.OfPlayer)
                {
                    if (job.def == JobDefOf.DropEquipment && !job.targetA.HasThing)
                        continue;
                    if (CombatFires.IsBeatJob(job.def) && job.targetA.Thing?.Spawned != true)
                        continue;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// A new intent (rwsim ExternalController::set_intent, following Pawn_JobTracker): an equal
        /// intent that has not failed changes nothing, as TryTakeOrderedJob keeps a job that is
        /// the same as the current one. Otherwise it is recorded with its failure cleared, and when
        /// the pawn runs an intent job that job ends (InterruptForced) and the tree starts the new
        /// intent's job at once. A job of another node (a melee reaction, a drug, a player order)
        /// runs on and the intent starts when it ends. Returns whether the intent changed.
        /// </summary>
        public static bool SetIntent(BrainPawnState state, BrainIntent intent, int tick)
        {
            if (intent.SameAs(state.Intent) && !state.IntentFailed)
            {
                return false;
            }

            Building_Turret previous = state.Intent.Kind == IntentKind.ManTurret
                ? state.Intent.Target.Thing as Building_Turret
                : null;
            intent.ChangedTick = tick;
            state.Intent = intent;
            state.IntentFailed = false;
            state.FailureNoticed = false;
            Pawn pawn = state.Pawn;
            bool leaving = previous != null && (intent.Kind != IntentKind.ManTurret || intent.Target.Thing != previous);
            if (leaving)
            {
                EndManning(pawn, previous);
            }

            if (state.ShelteredWorkActive && intent.Kind != IntentKind.Idle)
            {
                ShelteredWork.Exit(state, interruptJob: true);
            }

            if (RunsIntentJob(pawn))
            {
                ReplayHooks.RecordIntentInterrupt(pawn);
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
            else if (leaving && pawn.CurJob == null && pawn.Spawned && !pawn.Dead)
            {
                pawn.jobs?.CheckForJobOverride();
            }

            state.IntentJobId = RunsIntentJob(pawn) ? pawn.CurJob.loadID : -1;
            return true;
        }

        /// <summary>
        /// Marks the intent failed (rwsim fail_intent: a path failure, a target that went down or
        /// away) and, when the pawn runs the intent's job, ends it so the tree gives the wait at
        /// once; a burst already fired keeps going. Returns whether it was not failed before.
        /// </summary>
        public static bool FailIntent(BrainPawnState state)
        {
            if (state.IntentFailed || state.Intent.Kind == IntentKind.Native)
            {
                return false;
            }

            state.IntentFailed = true;
            Pawn pawn = state.Pawn;
            if (RunsIntentJob(pawn) && pawn.CurJob.def != JobDefOf.Wait_Combat)
            {
                ReplayHooks.RecordIntentInterrupt(pawn);
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }

            return true;
        }

        /// <summary>
        /// Checks that the target is still available on this map and the pawn can use the attack.
        /// </summary>
        public static bool AttackRunnable(Pawn pawn, BrainIntent intent)
        {
            if (!intent.Target.IsValid || intent.Verb == null)
            {
                return false;
            }

            Thing thing = intent.Target.Thing;
            if (thing != null && (!CombatSense.AttackTargetAvailable(thing) || thing.Map != pawn.Map))
            {
                return false;
            }

            return HasVerb(pawn, intent.Verb)
                && (intent.AimMode == Brain.Observation.CeAimMode.None ? intent.Verb.Available()
                    : CeDetector.Api.CanHit(intent.Verb, intent.AimMode, pawn.Position, intent.Target)
                      && CeDetector.Api.ApplyMode(intent.Verb, intent.AimMode));
        }

        /// <summary>Whether the verb is still one of the pawn's: its own, or its equipment's while it holds it.</summary>
        public static bool HasVerb(Pawn pawn, Verb verb)
        {
            if (verb.caster != pawn)
            {
                return false;
            }

            ThingWithComps source = verb.EquipmentSource;
            // MVCF reports the pawn itself as the source of its innate attacks.
            if (source == null || source == pawn)
            {
                return true;
            }

            return pawn.equipment != null && pawn.equipment.Contains(source)
                   || pawn.apparel != null && source is Apparel apparel && pawn.apparel.Contains(apparel);
        }

        /// <summary>
        /// Builds the combat job without issuing a player order. Returns null if the
        /// selected attack cannot be used at this range.
        /// </summary>
        public static Job ForceTargetJob(Pawn pawn, Verb verb, LocalTargetInfo target)
        {
            Job job;
            if (verb is Verb_Jump || verb is Verb_CastAbilityJump)
            {
                float range = verb.EffectiveRange;
                Map map = pawn.Map;
                IntVec3 dest = RCellFinder.BestOrderedGotoDestNear(target.Cell, pawn,
                    c => JumpUtility.ValidJumpTarget(pawn, map, c) && JumpUtility.CanHitTargetFrom(pawn, pawn.Position, c, range),
                    reachable: false);
                job = JobMaker.MakeJob(JobDefOf.CastJump, dest);
                job.verbToUse = verb;
                return job;
            }

            if (verb is Verb_LaunchProjectileStatic)
            {
                job = JobMaker.MakeJob(verb is Verb_LaunchProjectileStaticOneUse ? JobDefOf.UseVerbOnThingStaticReserve : JobDefOf.UseVerbOnThingStatic, target);
                job.verbToUse = verb;
                return job;
            }

            if (verb.verbProps.IsMeleeAttack)
            {
                if (!target.HasThing)
                    return null;

                job = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                job.playerForced = true;
                if (target.Thing is Pawn victim)
                {
                    job.killIncappedTarget = victim.Downed;
                }

                return job;
            }

            float minRange = verb.verbProps.EffectiveMinRange(target, pawn);
            if (pawn.Position.DistanceToSquared(target.Cell) < minRange * minRange && pawn.Position.AdjacentTo8WayOrInside(target.Cell))
            {
                return null;
            }

            // AttackStatic picks a verb again when it fires. If a threat closes in,
            // it can switch to melee against a bare cell. Keep ground fire on the selected verb.
            JobDef jobDef = JobDefOf.UseVerbOnThing;
            if (verb.verbProps.ai_IsWeapon)
                jobDef = target.HasThing ? JobDefOf.AttackStatic : JobDefOf.UseVerbOnThingStatic;

            job = JobMaker.MakeJob(jobDef, target);
            job.verbToUse = verb;
            job.endIfCantShootInMelee = true;
            return job;
        }
    }
}

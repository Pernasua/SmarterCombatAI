using System.Collections.Generic;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Settings;
using Verse;

namespace SmarterCombatAI.Observation.Families
{
    /// <summary>
    /// The context row (rwsim observation.cpp context_row), each field defined from the live game as the
    /// observation parity contract records (docs/observation.md):
    /// <list type="bullet">
    /// <item>role from the map's owner, and the seat training paired with it (defender: colonist;
    /// attacker and skirmisher: raider);</item>
    /// <item>the role's reward dials from the settings; VIP value, objective carrying and the allowed
    /// area 0, as in training;</item>
    /// <item>standing counts, strength and health shares;</item>
    /// <item>the raid's progress from its lords' triggers;</item>
    /// <item>the fight clock: elapsed ticks from the fight's start, shown up to the cap, against the
    /// role's horizon, with a timeout always;</item>
    /// <item>the nearest objective cell.</item>
    /// </list>
    /// </summary>
    internal sealed class ContextFamily
    {
        private readonly FieldSlot role;
        private readonly FieldSlot seat;
        private readonly FieldSlot valueOfLives;
        private readonly FieldSlot vipValue;
        private readonly FieldSlot carryingObjective;
        private readonly FieldSlot baseProtectionWeight;
        private readonly FieldSlot spiteWeight;
        private readonly FieldSlot hasAllowedArea;
        private readonly FieldSlot allowedRadius;
        private readonly FieldSlot allowedCenter;
        private readonly FieldSlot insideAllowedArea;
        private readonly FieldSlot standingTeammates;
        private readonly FieldSlot standingEnemies;
        private readonly FieldSlot strengthShare;
        private readonly FieldSlot healthShare;
        private readonly FieldSlot giveUpProgress;
        private readonly FieldSlot colonyDamageProgress;
        private readonly FieldSlot elapsedTicks;
        private readonly FieldSlot hasTimeout;
        private readonly FieldSlot ticksLeft;
        private readonly FieldSlot hasObjective;
        private readonly FieldSlot objective;
        private readonly FieldSlot inVacuum;

        public ContextFamily(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("context");
            role = f.OneHot("role", Labels.Role);
            seat = f.OneHot("seat", Labels.Seat);
            valueOfLives = f.Linear("value_of_lives");
            vipValue = f.Linear("vip_value");
            carryingObjective = f.Flag("carrying_objective");
            baseProtectionWeight = f.Linear("base_protection_weight");
            spiteWeight = f.Linear("spite_weight");
            hasAllowedArea = f.Flag("has_allowed_area");
            allowedRadius = f.Linear("allowed_radius");
            allowedCenter = f.RelPos("allowed_center");
            insideAllowedArea = f.Flag("inside_allowed_area");
            standingTeammates = f.Log1p("standing_teammates");
            standingEnemies = f.Log1p("standing_enemies");
            strengthShare = f.Linear("strength_share");
            healthShare = f.Linear("health_share");
            giveUpProgress = f.Linear("give_up_progress");
            colonyDamageProgress = f.Linear("colony_damage_progress");
            elapsedTicks = f.Ticks("elapsed_ticks");
            hasTimeout = f.Flag("has_timeout");
            ticksLeft = f.Ticks("ticks_left");
            hasObjective = f.Flag("has_objective");
            objective = f.RelPos("objective");
            inVacuum = f.Flag("in_vacuum");
        }

        public void Write(ObservationBuilder builder)
        {
            DecisionContext context = builder.Context;
            BrainSettings settings = SmarterCombatAIMod.Settings;
            Pawn pawn = context.Pawn;
            RowWriter w = builder.Frame.Context.Writer(0);

            TeamRole teamRole = context.Role;
            if (inVacuum.Present) w.Flag(inVacuum, PawnReader.InVacuum(context.Map));
            w.OneHot(role, (int)teamRole);
            w.OneHot(seat, FightHorizon.SeatIndex(teamRole));
            RewardDials dials = settings.DialsFor(teamRole);
            w.Linear(valueOfLives, dials.ValueOfLives);
            w.Linear(vipValue, DecisionContext.VipValue(pawn));
            w.Flag(carryingObjective, DecisionContext.CarriesObjective(pawn));
            w.Linear(baseProtectionWeight, dials.BaseProtectionWeight);
            w.Linear(spiteWeight, dials.SpiteWeight);

            // The allowed area stays out of the observation, as in training; the Move mask honours it.
            w.Flag(hasAllowedArea, false);
            w.Linear(allowedRadius, 0f);
            w.RelPos(allowedCenter, 0, 0);
            w.Flag(insideAllowedArea, false);

            w.Log1p(standingTeammates, context.StandingTeammates);
            w.Log1p(standingEnemies, context.StandingEnemies);
            int total = context.StandingTeammates + context.StandingEnemies;
            w.Linear(strengthShare, total > 0 ? (float)context.StandingTeammates / total : 0f);
            w.Linear(healthShare, HealthShare(context));

            int cap = settings.FightClockCapTicks;
            float giveUp = 0f;
            float damage = 0f;
            if (teamRole != TeamRole.Skirmisher)
            {
                context.Fight.RaidProgress(cap, out giveUp, out damage);
            }

            w.Linear(giveUpProgress, giveUp);
            w.Linear(colonyDamageProgress, damage);
            int horizon = teamRole == TeamRole.Skirmisher ? settings.SkirmishHorizonTicks : settings.RaidHorizonTicks;
            int elapsed = FightHorizon.ShownElapsed(context.Fight?.ElapsedTicks ?? 0, cap, horizon);
            w.Ticks(elapsedTicks, elapsed);
            w.Flag(hasTimeout, true);
            w.Ticks(ticksLeft, FightHorizon.TicksLeft(elapsed, horizon));

            List<IntVec3> objectives = context.Objectives;
            IntVec3 nearest = IntVec3.Invalid;
            int best = int.MaxValue;
            for (int i = 0; i < objectives.Count; i++)
            {
                int distance = (objectives[i] - pawn.Position).LengthHorizontalSquared;
                if (objectives[i].IsValid && distance < best)
                {
                    best = distance;
                    nearest = objectives[i];
                }
            }

            w.Flag(hasObjective, nearest.IsValid);
            w.RelPos(objective, nearest.IsValid ? nearest.x - pawn.Position.x : 0, nearest.IsValid ? nearest.z - pawn.Position.z : 0);
        }

        // The team's standing health over both sides': the pawn's and its teammate rows', against the
        // enemy rows' (rwsim context_row health_share).
        private static float HealthShare(DecisionContext context)
        {
            float team = context.Pawn.Downed ? 0f : context.Pawn.health.summaryHealth.SummaryHealthPercent;
            for (int i = 0; i < context.Teammates.Count; i++)
            {
                if (!context.Teammates[i].Downed)
                {
                    team += context.Teammates[i].health.summaryHealth.SummaryHealthPercent;
                }
            }

            float enemy = 0f;
            for (int i = 0; i < context.Enemies.Count; i++)
            {
                if (!context.Enemies[i].Downed)
                {
                    enemy += context.Enemies[i].health.summaryHealth.SummaryHealthPercent;
                }
            }

            return team + enemy > 0f ? team / (team + enemy) : 0f;
        }
    }
}

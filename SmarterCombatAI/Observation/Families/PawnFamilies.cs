using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Observation.Families
{
    /// <summary>What teammate and enemy rows both compute of the row's pawn (rwsim pawn_suite_row).</summary>
    internal static class PawnRows
    {
        /// <summary>The v2 fields of the row's pawn, with the down model both ways between it and the deciding pawn.</summary>
        public static PawnSuite Suite(ObservationBuilder builder, Pawn other, WeaponSummary theirWeapon, ArmorRatings theirArmor)
        {
            var suite = new PawnSuite
            {
                Invisible = other.IsPsychologicallyInvisible(),
                DrugBuffTicks = PawnReader.DrugBuffTicksLeft(other),
                Berserk = PawnReader.Berserk(other),
                InSmoke = PawnReader.InSmoke(other),
                ReadyAbilities = Usables.CountReady(other, builder.UsableScratch, builder.UsesCombatExtended),
                ShotsToDownThem = PawnReader.ShotsToDown(builder.MyWeapon, other, theirArmor),
                ShotsToDownMe = PawnReader.ShotsToDown(theirWeapon, builder.Context.Pawn, builder.MyArmor),
            };
            PawnReader.EffectTicks(other, out suite.BuffTicks, out suite.DebuffTicks);
            PawnReader.ShieldCover(other, out suite.InsideShield, out _, out _);
            PsychicState psychic = PawnReader.Psychic(other);
            suite.Psyfocus = psychic.Psyfocus;
            suite.EntropyFraction = psychic.EntropyFraction;
            return suite;
        }
    }

    /// <summary>
    /// The teammate rows (rwsim observation.cpp teammate_row): position, health, flight, main attack,
    /// shield, carried drugs, its cover from the nearest standing enemy, who controls it and, when the
    /// tier lets the team see intents, its intent under the brain; its stance; the v2 suite; v4's fire.
    /// </summary>
    internal sealed class TeammateFamily
    {
        private readonly FieldSlot pos;
        private readonly HealthFields health;
        private readonly CePawnFields ce;
        private readonly FieldSlot downed;
        private readonly FieldSlot fleeing;
        private readonly WeaponFields weapon;
        private readonly FieldSlot shieldEnergy;
        private readonly FieldSlot hasShield;
        private readonly FieldSlot combatDrugs;
        private readonly FieldSlot cover;
        private readonly FieldSlot vipValue;
        private readonly FieldSlot carryingObjective;
        private readonly FieldSlot controller;
        private readonly FieldSlot intentKnown;
        private readonly FieldSlot intent;
        private readonly FieldSlot intentHasTarget;
        private readonly FieldSlot intentTarget;
        private readonly FieldSlot intentAge;
        private readonly StanceFields stance;
        private readonly PawnSuiteFields suite;
        private readonly VacuumPawnFields vacuum;
        private readonly FieldSlot isOnFire;

        public TeammateFamily(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("teammate");
            vacuum = new VacuumPawnFields(f);
            pos = f.RelPos("pos");
            health = new HealthFields(f);
            ce = new CePawnFields(f);
            downed = f.Flag("downed");
            fleeing = f.Flag("fleeing");
            weapon = new WeaponFields(f);
            shieldEnergy = f.Linear("shield_energy");
            hasShield = f.Flag("has_shield");
            combatDrugs = f.Linear("combat_drugs");
            cover = f.Linear("cover");
            vipValue = f.Linear("vip_value");
            carryingObjective = f.Flag("is_carrying_objective");
            controller = f.OneHot("controller", Labels.Controller);
            intentKnown = f.Flag("intent_known");
            intent = f.OneHot("intent", Labels.Intent);
            intentHasTarget = f.Flag("intent_has_target");
            intentTarget = f.RelPos("intent_target");
            intentAge = f.Ticks("intent_age");
            stance = new StanceFields(f);
            suite = new PawnSuiteFields(f);
            isOnFire = f.Flag("is_on_fire");
        }

        public void Write(ObservationBuilder builder)
        {
            FamilySlots<Pawn> rows = builder.Frame.Teammates;
            for (int row = 0; row < rows.Count; row++)
            {
                WriteRow(builder, rows.Writer(row), rows[row]);
            }
        }

        private void WriteRow(ObservationBuilder builder, RowWriter w, Pawn mate)
        {
            DecisionContext context = builder.Context;
            Pawn pawn = context.Pawn;
            vacuum.Write(w, mate);
            w.RelPos(pos, mate.Position.x - pawn.Position.x, mate.Position.z - pawn.Position.z);
            health.Write(w, PawnReader.Health(mate));
            w.Flag(downed, mate.Downed);
            w.Flag(fleeing, PawnReader.Fleeing(mate));
            WeaponSummary theirWeapon = PawnReader.Weapon(mate);
            ArmorRatings armor;
            if (builder.UsesCombatExtended)
            {
                Verb primary = DecisionContext.PrimarySlot(mate).Verb;
                theirWeapon = CeDetector.Api.Weapon(primary, theirWeapon);
                CePawnValues state = CeDetector.Api.PawnState(mate, primary, false);
                ce.Write(w, state);
                armor = CeDetector.Api.ArmorRatingsOf(mate, state);
            }
            else
            {
                armor = PawnReader.Armor(mate);
            }
            weapon.Write(w, theirWeapon);
            CompShield shield = PawnReader.Shield(mate);
            w.Linear(shieldEnergy, PawnReader.ShieldFraction(shield));
            w.Flag(hasShield, shield != null);
            w.Linear(combatDrugs, PawnReader.CarriedCombatDrugs(mate));
            w.Linear(cover, CoverFromNearestStandingEnemy(context, mate));
            w.Linear(vipValue, DecisionContext.VipValue(mate));
            w.Flag(carryingObjective, DecisionContext.CarriesObjective(mate));

            bool controlled = BrainControl.IsControlled(mate);
            w.OneHot(controller, controlled ? 1 : 0);
            bool known = controlled && context.Tier.SeeIntents;
            w.Flag(intentKnown, known);
            if (known)
            {
                BrainIntent theirs = BrainControl.Intent(mate);
                w.OneHot(intent, (int)(theirs.Kind == IntentKind.ManTurret ? IntentKind.Idle : theirs.Kind));
                IntVec3 cell = theirs.Target.IsValid ? theirs.Target.Cell : IntVec3.Invalid;
                w.Flag(intentHasTarget, cell.IsValid);
                w.RelPos(intentTarget, cell.IsValid ? cell.x - pawn.Position.x : 0, cell.IsValid ? cell.z - pawn.Position.z : 0);
                w.Ticks(intentAge, theirs.ChangedTick >= 0 ? context.Tick - theirs.ChangedTick : 0);
            }
            else
            {
                w.OneHot(intent, -1);
                w.Flag(intentHasTarget, false);
                w.RelPos(intentTarget, 0, 0);
                w.Ticks(intentAge, 0);
            }

            stance.Write(w, PawnReader.Stance(mate));
            suite.Write(w, PawnRows.Suite(builder, mate, theirWeapon, armor));
            w.Flag(isOnFire, mate.GetAttachment(ThingDefOf.Fire) != null);
        }

        // The teammate's cover from the first standing enemy row (CoverUtility.CalculateOverallBlockChance).
        private static float CoverFromNearestStandingEnemy(DecisionContext context, Pawn mate)
        {
            for (int i = 0; i < context.Enemies.Count; i++)
            {
                if (!context.Enemies[i].Downed)
                {
                    return CoverUtility.CalculateOverallBlockChance(mate, context.Enemies[i].Position, context.Map);
                }
            }

            return 0f;
        }
    }

    /// <summary>
    /// The enemy rows (rwsim observation.cpp enemy_row): position, health, flight, main attack, armor,
    /// shield, stance; the pair features (hit chance each way by ShotReport.HitReportFor, cover each way
    /// by CoverUtility.CalculateOverallBlockChance, DPS after armor each way, time to reach it in melee,
    /// a teammate in the line of fire), the Attack mask's verdicts on it, whether it sees the pawn
    /// (AttackTargetFinder.CanSee) and aims at it, how many teammates target it; and the v2 suite.
    /// </summary>
    internal sealed class EnemyFamily
    {
        private readonly FieldSlot pos;
        private readonly HealthFields health;
        private readonly CePawnFields ce;
        private readonly FieldSlot downed;
        private readonly FieldSlot fleeing;
        private readonly WeaponFields weapon;
        private readonly FieldSlot armorSharp;
        private readonly FieldSlot armorBlunt;
        private readonly FieldSlot armorHeat;
        private readonly FieldSlot shieldEnergy;
        private readonly FieldSlot hasShield;
        private readonly StanceFields stance;
        private readonly FieldSlot myHitChance;
        private readonly FieldSlot theirHitChance;
        private readonly FieldSlot myCover;
        private readonly FieldSlot theirCover;
        private readonly FieldSlot myDps;
        private readonly FieldSlot theirDps;
        private readonly FieldSlot meleeReachable;
        private readonly FieldSlot meleeEta;
        private readonly FieldSlot allyInLineOfFire;
        private readonly FieldSlot canShootNow;
        private readonly FieldSlot penetrateThemSharp;
        private readonly FieldSlot penetrateThemBlunt;
        private readonly FieldSlot penetrateMeSharp;
        private readonly FieldSlot penetrateMeBlunt;
        private readonly FieldSlot canMeleeNow;
        private readonly FieldSlot seesMe;
        private readonly FieldSlot aimingAtMe;
        private readonly FieldSlot teammatesTargeting;
        private readonly PawnSuiteFields suite;
        private readonly VacuumPawnFields vacuum;
        private readonly LineOfFire lineOfFire = new LineOfFire();

        public EnemyFamily(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("enemy");
            vacuum = new VacuumPawnFields(f);
            pos = f.RelPos("pos");
            health = new HealthFields(f);
            ce = new CePawnFields(f);
            downed = f.Flag("downed");
            fleeing = f.Flag("fleeing");
            weapon = new WeaponFields(f);
            armorSharp = f.Linear("armor_sharp");
            armorBlunt = f.Linear("armor_blunt");
            armorHeat = f.Linear("armor_heat");
            shieldEnergy = f.Linear("shield_energy");
            hasShield = f.Flag("has_shield");
            stance = new StanceFields(f);
            myHitChance = f.Linear("my_hit_chance");
            theirHitChance = f.Linear("their_hit_chance");
            myCover = f.Linear("my_cover");
            theirCover = f.Linear("their_cover");
            myDps = f.Log1p("my_dps");
            theirDps = f.Log1p("their_dps");
            meleeReachable = f.Flag("melee_reachable");
            meleeEta = f.Ticks("melee_eta");
            allyInLineOfFire = f.Flag("ally_in_line_of_fire");
            canShootNow = f.Flag("can_shoot_now");
            penetrateThemSharp = f.Linear("can_penetrate_them_sharp");
            penetrateThemBlunt = f.Linear("can_penetrate_them_blunt");
            penetrateMeSharp = f.Linear("they_can_penetrate_me_sharp");
            penetrateMeBlunt = f.Linear("they_can_penetrate_me_blunt");
            canMeleeNow = f.Flag("can_melee_now");
            seesMe = f.Flag("sees_me");
            aimingAtMe = f.Flag("aiming_at_me");
            teammatesTargeting = f.Linear("teammates_targeting");
            suite = new PawnSuiteFields(f);
        }

        public void Write(ObservationBuilder builder)
        {
            FamilySlots<Pawn> rows = builder.Frame.Enemies;
            for (int row = 0; row < rows.Count; row++)
            {
                WriteRow(builder, rows.Writer(row), row, rows[row]);
            }
        }

        /// <summary>
        /// The chance a shot of the shooter's verb from where it stands hits the target there:
        /// ShotReport.HitReportFor's TotalEstimatedHitChance, 0 without a shoot line.
        /// </summary>
        public static float HitChance(Thing shooter, Verb verb, Pawn target)
        {
            ShotReport report = ShotReport.HitReportFor(shooter, verb, target);
            return report.ShootLine.Source.IsValid ? report.TotalEstimatedHitChance : 0f;
        }

        /// <summary>
        /// rwsim dps_after_armor (vanilla): the ranged DPS at the hit chance against the victim's armor of
        /// the damage's category, else the melee DPS against sharp armor.
        /// </summary>
        public static float DpsAfterArmor(WeaponSummary weapon, float hitChance, ArmorRatings victim)
        {
            if (weapon.Ranged)
            {
                float rating = weapon.ArmorStat == null ? 0f : victim.Of(weapon.ArmorStat);
                return weapon.RangedDps * hitChance * PawnReader.ArmorDamageFactor(rating, weapon.ArmorPenetration);
            }

            return weapon.MeleeDps * PawnReader.ArmorDamageFactor(victim.Sharp, weapon.MeleeArmorPenetration);
        }

        private void WriteRow(ObservationBuilder builder, RowWriter w, int row, Pawn enemy)
        {
            DecisionContext context = builder.Context;
            Pawn pawn = context.Pawn;
            vacuum.Write(w, enemy);
            w.RelPos(pos, enemy.Position.x - pawn.Position.x, enemy.Position.z - pawn.Position.z);
            health.Write(w, PawnReader.Health(enemy));
            w.Flag(downed, enemy.Downed);
            w.Flag(fleeing, PawnReader.Fleeing(enemy));
            Verb theirVerb = DecisionContext.PrimarySlot(enemy).Verb;
            WeaponSummary theirWeapon = PawnReader.Weapon(enemy);
            ArmorRatings armor;
            if (builder.UsesCombatExtended)
            {
                theirWeapon = CeDetector.Api.Weapon(theirVerb, theirWeapon);
                CePawnValues state = CeDetector.Api.PawnState(enemy, theirVerb, false);
                ce.Write(w, state);
                armor = CeDetector.Api.ArmorRatingsOf(enemy, state);
            }
            else
            {
                armor = PawnReader.Armor(enemy);
            }
            weapon.Write(w, theirWeapon);
            w.Linear(armorSharp, armor.Sharp);
            w.Linear(armorBlunt, armor.Blunt);
            w.Linear(armorHeat, armor.Heat);
            CompShield shield = PawnReader.Shield(enemy);
            w.Linear(shieldEnergy, PawnReader.ShieldFraction(shield));
            w.Flag(hasShield, shield != null);
            stance.Write(w, PawnReader.Stance(enemy));
            suite.Write(w, PawnRows.Suite(builder, enemy, theirWeapon, armor));
            if (!pawn.Spawned)
            {
                return;
            }

            float mine = 0f;
            if (context.Primary.Present && !context.Primary.Melee)
            {
                mine = HitChance(pawn, context.Primary.Verb, enemy);
            }

            float theirs = 0f;
            if (theirVerb != null && theirWeapon.Ranged)
            {
                theirs = HitChance(enemy, theirVerb, pawn);
            }

            w.Linear(myHitChance, mine);
            w.Linear(theirHitChance, theirs);
            w.Linear(myCover, CoverUtility.CalculateOverallBlockChance(pawn, enemy.Position, context.Map));
            w.Linear(theirCover, CoverUtility.CalculateOverallBlockChance(enemy, pawn.Position, context.Map));
            w.Log1p(myDps, DpsAfterArmor(builder.MyWeapon, mine, armor));
            w.Log1p(theirDps, DpsAfterArmor(theirWeapon, theirs, builder.MyArmor));

            int eta = -1;
            for (int i = 0; i < GenAdj.AdjacentCellsAndInside.Length; i++)
            {
                int ticks = context.TravelTicks(enemy.Position + GenAdj.AdjacentCellsAndInside[i]);
                if (ticks >= 0 && (eta < 0 || ticks < eta))
                {
                    eta = ticks;
                }
            }

            w.Flag(meleeReachable, eta >= 0);
            w.Ticks(meleeEta, eta > 0 ? eta : 0);
            w.Flag(allyInLineOfFire, lineOfFire.HasStandingTeammate(context, enemy));
            if (builder.UsesCombatExtended)
            {
                CePenetration minePen = CeDetector.Api.Penetration(builder.Context.Primary.Verb ?? builder.Context.Melee.Verb);
                CePenetration theirPen = CeDetector.Api.Penetration(theirVerb ?? DecisionContext.FirstMeleeVerb(enemy));
                w.Linear(penetrateThemSharp, CeDetector.Api.Armor(enemy, StatDefOf.ArmorRating_Sharp, minePen.Sharp));
                w.Linear(penetrateThemBlunt, CeDetector.Api.Armor(enemy, StatDefOf.ArmorRating_Blunt, minePen.Blunt));
                w.Linear(penetrateMeSharp, CeDetector.Api.Armor(context.Pawn, StatDefOf.ArmorRating_Sharp, theirPen.Sharp));
                w.Linear(penetrateMeBlunt, CeDetector.Api.Armor(context.Pawn, StatDefOf.ArmorRating_Blunt, theirPen.Blunt));
            }

            w.Flag(canShootNow, AttackMask.AllowsPrimary(builder.Frame, "enemy", row));
            w.Flag(canMeleeNow, AttackMask.Allows(builder.Frame, "enemy", row, "melee"));
            w.Flag(seesMe, enemy.CanSee(pawn));
            w.Flag(aimingAtMe, PawnReader.AimTarget(enemy) == pawn);
            int targeting = 0;
            for (int i = 0; i < context.Teammates.Count; i++)
            {
                Pawn mate = context.Teammates[i];
                if (!mate.Downed && IntentOrAim(mate) == enemy)
                {
                    targeting++;
                }
            }

            w.Linear(teammatesTargeting, targeting);
        }

        // rwsim intent_or_aim: what the stance or attack job aims at, else an Attack intent's thing.
        private static Thing IntentOrAim(Pawn pawn)
        {
            Thing aim = PawnReader.AimTarget(pawn);
            if (aim != null)
            {
                return aim;
            }

            BrainIntent intent = BrainControl.Intent(pawn);
            return intent.Kind == IntentKind.Attack ? intent.Target.Thing : null;
        }

        /// <summary>
        /// A standing teammate on the line of sight from the pawn to the enemy (the ends left out) where a
        /// shot could hit it (VerbUtility.InterceptChanceFactorFromDistance above 0). One visitor, reused.
        /// </summary>
        private sealed class LineOfFire
        {
            private readonly Action<IntVec3> visit;
            private DecisionContext context;
            private IntVec3 start;
            private IntVec3 end;
            private Vector3 origin;
            private bool found;

            public LineOfFire()
            {
                visit = Visit;
            }

            public bool HasStandingTeammate(DecisionContext decision, Pawn enemy)
            {
                context = decision;
                start = decision.Pawn.Position;
                end = enemy.Position;
                origin = start.ToVector3Shifted();
                found = false;
                GenSight.PointsOnLineOfSight(start, end, visit);
                context = null;
                return found;
            }

            private void Visit(IntVec3 cell)
            {
                if (found || cell == start || cell == end)
                {
                    return;
                }

                List<Pawn> mates = context.Teammates;
                for (int i = 0; i < mates.Count; i++)
                {
                    if (!mates[i].Downed && mates[i].Position == cell && VerbUtility.InterceptChanceFactorFromDistance(origin, cell) > 0f)
                    {
                        found = true;
                        return;
                    }
                }
            }
        }
    }
}

using SmarterCombatAI.Brain.Observation;

namespace SmarterCombatAI.Observation.Families
{
    /// <summary>The one-hot and multi-hot label lists the families encode with (rwsim env/observation.cpp).</summary>
    internal static class Labels
    {
        public static readonly string[] Stance = { "mobile", "warmup", "cooldown" };
        public static readonly string[] Intent = { "native", "idle", "move", "attack" };
        public static readonly string[] Controller = { "vanilla", "policy", "bot" };
        public static readonly string[] Relation = { "friendly", "hostile", "neutral" };
        public static readonly string[] Role = { "attacker", "defender", "skirmisher" };
        public static readonly string[] Seat = { "raider", "ally", "colonist" };
        public static readonly string[] VerbSlot = { "primary", "melee" };
        public static readonly string[] HazardKind = { "explosive_projectile", "wick", "fire" };
        public static readonly string[] DamageKind = { "bomb", "flame", "emp", "other" };
        public static readonly string[] AreaKind = { "shield", "smoke", "wall" };
    }

    /// <summary>The health fields of the self, teammate and enemy rows (rwsim write_health).</summary>
    internal sealed class HealthFields
    {
        private readonly FieldSlot summaryHealth;
        private readonly FieldSlot pain;
        private readonly FieldSlot consciousness;
        private readonly FieldSlot moving;
        private readonly FieldSlot manipulation;
        private readonly FieldSlot sight;
        private readonly FieldSlot bleedRate;
        private readonly FieldSlot ticksToDeath;

        public HealthFields(FamilyBinding f)
        {
            summaryHealth = f.Linear("summary_health");
            pain = f.Linear("pain");
            consciousness = f.Linear("consciousness");
            moving = f.Linear("moving");
            manipulation = f.Linear("manipulation");
            sight = f.Linear("sight");
            bleedRate = f.Log1p("bleed_rate");
            ticksToDeath = f.Ticks("ticks_to_death_by_blood_loss");
        }

        public void Write(RowWriter w, HealthSummary h)
        {
            w.Linear(summaryHealth, h.SummaryHealth);
            w.Linear(pain, h.Pain);
            w.Linear(consciousness, h.Consciousness);
            w.Linear(moving, h.Moving);
            w.Linear(manipulation, h.Manipulation);
            w.Linear(sight, h.Sight);
            w.Log1p(bleedRate, h.BleedRate);
            w.Ticks(ticksToDeath, h.TicksToDeathByBloodLoss);
        }
    }

    /// <summary>The stance fields of the self, teammate and enemy rows (rwsim write_stance).</summary>
    internal sealed class StanceFields
    {
        private readonly FieldSlot stance;
        private readonly FieldSlot warmup;
        private readonly FieldSlot cooldown;
        private readonly FieldSlot burstShotsLeft;
        private readonly FieldSlot stun;
        private readonly FieldSlot stagger;
        private readonly FieldSlot staggerFactor;

        public StanceFields(FamilyBinding f)
        {
            stance = f.OneHot("stance", Labels.Stance);
            warmup = f.Ticks("warmup_ticks_left");
            cooldown = f.Ticks("cooldown_ticks_left");
            burstShotsLeft = f.Linear("burst_shots_left");
            stun = f.Ticks("stun_ticks_left");
            stagger = f.Ticks("stagger_ticks_left");
            staggerFactor = f.Linear("stagger_move_speed_factor");
        }

        public void Write(RowWriter w, StanceState s)
        {
            w.OneHot(stance, s.Kind);
            w.Ticks(warmup, s.Warmup);
            w.Ticks(cooldown, s.Cooldown);
            w.Linear(burstShotsLeft, s.BurstShotsLeft);
            w.Ticks(stun, s.Stun);
            w.Ticks(stagger, s.Stagger);
            w.Linear(staggerFactor, s.StaggerMoveSpeedFactor);
        }
    }

    /// <summary>The main-attack fields of the teammate and enemy rows (rwsim write_weapon of a WeaponSummary).</summary>
    internal sealed class WeaponFields
    {
        private readonly FieldSlot ranged;
        private readonly FieldSlot range;
        private readonly FieldSlot minRange;
        private readonly FieldSlot warmup;
        private readonly FieldSlot cooldown;
        private readonly FieldSlot burstShots;
        private readonly FieldSlot burstInterval;
        private readonly FieldSlot damage;
        private readonly FieldSlot armorPenetration;
        private readonly FieldSlot stoppingPower;
        private readonly FieldSlot rangedDps;
        private readonly FieldSlot meleeDps;
        private readonly FieldSlot meleeArmorPenetration;
        private readonly FieldSlot explosionRadius;
        private readonly FieldSlot targetsCells;
        private readonly FieldSlot accuracyTouch;
        private readonly FieldSlot accuracyShort;
        private readonly FieldSlot accuracyMedium;
        private readonly FieldSlot accuracyLong;

        public WeaponFields(FamilyBinding f)
        {
            ranged = f.Flag("weapon_ranged");
            range = f.Linear("weapon_range");
            minRange = f.Linear("weapon_min_range");
            warmup = f.Ticks("weapon_warmup");
            cooldown = f.Ticks("weapon_cooldown");
            burstShots = f.Linear("weapon_burst_shots");
            burstInterval = f.Ticks("weapon_burst_interval");
            damage = f.Log1p("weapon_damage");
            armorPenetration = f.Linear("weapon_armor_penetration");
            stoppingPower = f.Linear("weapon_stopping_power");
            rangedDps = f.Log1p("weapon_ranged_dps");
            meleeDps = f.Log1p("melee_dps");
            meleeArmorPenetration = f.Linear("melee_armor_penetration");
            explosionRadius = f.Linear("weapon_explosion_radius");
            targetsCells = f.Flag("weapon_targets_cells");
            accuracyTouch = f.Linear("weapon_accuracy_touch");
            accuracyShort = f.Linear("weapon_accuracy_short");
            accuracyMedium = f.Linear("weapon_accuracy_medium");
            accuracyLong = f.Linear("weapon_accuracy_long");
        }

        public void Write(RowWriter w, WeaponSummary s)
        {
            w.Flag(ranged, s.Ranged);
            w.Linear(range, s.Range);
            w.Linear(minRange, s.MinRange);
            w.Ticks(warmup, s.WarmupTicks);
            w.Ticks(cooldown, s.CooldownTicks);
            w.Linear(burstShots, s.BurstShots);
            w.Ticks(burstInterval, s.BurstIntervalTicks);
            w.Log1p(damage, s.Damage);
            w.Linear(armorPenetration, s.ArmorPenetration);
            w.Linear(stoppingPower, s.StoppingPower);
            w.Log1p(rangedDps, s.RangedDps);
            w.Log1p(meleeDps, s.MeleeDps);
            w.Linear(meleeArmorPenetration, s.MeleeArmorPenetration);
            w.Linear(explosionRadius, s.ExplosionRadius);
            w.Flag(targetsCells, s.CanTargetLocations);
            w.Linear(accuracyTouch, s.AccuracyTouch);
            w.Linear(accuracyShort, s.AccuracyShort);
            w.Linear(accuracyMedium, s.AccuracyMedium);
            w.Linear(accuracyLong, s.AccuracyLong);
        }
    }

    /// <summary>The v2 fields teammate and enemy rows share (rwsim write_pawn_suite).</summary>
    internal struct PawnSuite
    {
        public bool Invisible;
        public int DrugBuffTicks;
        public int BuffTicks;
        public int DebuffTicks;
        public bool Berserk;
        public bool InSmoke;
        public bool InsideShield;
        public float Psyfocus;
        public float EntropyFraction;
        public int ReadyAbilities;
        public int ShotsToDownThem;
        public int ShotsToDownMe;
    }

    internal sealed class PawnSuiteFields
    {
        private readonly FieldSlot invisible;
        private readonly FieldSlot drugBuff;
        private readonly FieldSlot buff;
        private readonly FieldSlot debuff;
        private readonly FieldSlot berserk;
        private readonly FieldSlot inSmoke;
        private readonly FieldSlot insideShield;
        private readonly FieldSlot psyfocus;
        private readonly FieldSlot entropyFraction;
        private readonly FieldSlot readyAbilities;
        private readonly FieldSlot shotsToDownThem;
        private readonly FieldSlot shotsToDownMe;

        public PawnSuiteFields(FamilyBinding f)
        {
            invisible = f.Flag("is_invisible");
            drugBuff = f.Ticks("drug_buff_ticks_left");
            buff = f.Ticks("buff_ticks_left");
            debuff = f.Ticks("debuff_ticks_left");
            berserk = f.Flag("berserk");
            inSmoke = f.Flag("in_smoke");
            insideShield = f.Flag("inside_shield");
            psyfocus = f.Linear("psyfocus");
            entropyFraction = f.Linear("entropy_fraction");
            readyAbilities = f.Linear("ready_abilities_count");
            shotsToDownThem = f.Log1p("shots_to_down_them");
            shotsToDownMe = f.Log1p("shots_to_down_me");
        }

        public void Write(RowWriter w, PawnSuite s)
        {
            w.Flag(invisible, s.Invisible);
            w.Ticks(drugBuff, s.DrugBuffTicks);
            w.Ticks(buff, s.BuffTicks);
            w.Ticks(debuff, s.DebuffTicks);
            w.Flag(berserk, s.Berserk);
            w.Flag(inSmoke, s.InSmoke);
            w.Flag(insideShield, s.InsideShield);
            w.Linear(psyfocus, s.Psyfocus);
            w.Linear(entropyFraction, s.EntropyFraction);
            w.Linear(readyAbilities, s.ReadyAbilities);
            w.Log1p(shotsToDownThem, s.ShotsToDownThem);
            w.Log1p(shotsToDownMe, s.ShotsToDownMe);
        }
    }
}

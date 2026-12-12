using SmarterCombatAI.Control;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.Observation.Families
{
    /// <summary>
    /// The verb rows (rwsim observation.cpp verb_row): one per present Attack verb slot, at the slot's row
    /// ("primary", "melee"). Each shows the verb's range, warmup and cooldown; the primary row the
    /// main ranged attack's burst, damage, armor penetration, DPS and accuracy; the melee row its first
    /// verb's damage and the pawn's MeleeArmorPenetration and MeleeDPS.
    /// </summary>
    internal sealed class VerbFamily
    {
        private readonly FieldSlot slot;
        private readonly CeVerbFields ce;
        private readonly FieldSlot melee;
        private readonly FieldSlot available;
        private readonly FieldSlot range;
        private readonly FieldSlot minRange;
        private readonly FieldSlot warmup;
        private readonly FieldSlot cooldown;
        private readonly FieldSlot burstShots;
        private readonly FieldSlot burstInterval;
        private readonly FieldSlot damage;
        private readonly FieldSlot armorPenetration;
        private readonly FieldSlot dps;
        private readonly FieldSlot stoppingPower;
        private readonly FieldSlot explosionRadius;
        private readonly FieldSlot targetsCells;
        private readonly FieldSlot accuracyTouch;
        private readonly FieldSlot accuracyShort;
        private readonly FieldSlot accuracyMedium;
        private readonly FieldSlot accuracyLong;

        public VerbFamily(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("verb");
            slot = f.OneHot("slot", Labels.VerbSlot);
            ce = new CeVerbFields(f);
            melee = f.Flag("melee");
            available = f.Flag("available");
            range = f.Linear("range");
            minRange = f.Linear("min_range");
            warmup = f.Ticks("warmup");
            cooldown = f.Ticks("cooldown");
            burstShots = f.Linear("burst_shots");
            burstInterval = f.Ticks("burst_interval");
            damage = f.Log1p("damage");
            armorPenetration = f.Linear("armor_penetration");
            dps = f.Log1p("dps");
            stoppingPower = f.Linear("stopping_power");
            explosionRadius = f.Linear("explosion_radius");
            targetsCells = f.Flag("targets_cells");
            accuracyTouch = f.Linear("accuracy_touch");
            accuracyShort = f.Linear("accuracy_short");
            accuracyMedium = f.Linear("accuracy_medium");
            accuracyLong = f.Linear("accuracy_long");
        }

        public void Write(ObservationBuilder builder)
        {
            DecisionContext context = builder.Context;
            FamilySlots<Verb> verbs = builder.Frame.Verbs;
            for (int row = 0; row < verbs.Capacity; row++)
            {
                if (!verbs.Has(row))
                {
                    continue;
                }

                string name = builder.Schema.Actions.VerbSlots[row];
                VerbSlot verb = context.SlotNamed(name);
                RowWriter writer = verbs.Writer(row);
                WeaponSummary weapon = builder.MyWeapon;
                if (builder.UsesCombatExtended)
                {
                    CeVerbValues state = CeDetector.Api.VerbState(context.Pawn, verb.Verb);
                    ce.Write(writer, row, state);
                    if (!verb.Melee)
                        weapon = CeDetector.Api.ForMode(context.Pawn, verb.Verb, CeAimModes.OfSlot(name), weapon, state.Recoil);
                }

                WriteRow(writer, verb, context, weapon, CeAimModes.OfSlot(name));
            }
        }

        private void WriteRow(RowWriter w, VerbSlot verbSlot, DecisionContext context, WeaponSummary weapon, CeAimMode aimMode)
        {
            Pawn pawn = context.Pawn;
            Verb verb = verbSlot.Verb;
            w.OneHot(slot, verbSlot.Melee ? 1 : 0);
            w.Flag(melee, verbSlot.Melee);
            w.Flag(available, context.CanAct && (aimMode == CeAimMode.None || CeDetector.Api.CanFire(verb)) && verb.Available());
            w.Linear(range, verb.EffectiveRange);
            w.Linear(minRange, verb.verbProps.EffectiveMinRange(LocalTargetInfo.Invalid, pawn));
            w.Ticks(warmup, verbSlot.Melee ? PawnReader.WarmupTicks(verb, pawn) : weapon.WarmupTicks);
            w.Ticks(cooldown, verb.verbProps.AdjustedCooldownTicks(verb, pawn));
            if (verbSlot.Melee)
            {
                w.Linear(burstShots, 0f);
                w.Ticks(burstInterval, 0);
                w.Log1p(damage, verb.verbProps.AdjustedMeleeDamageAmount(verb, pawn));
                w.Linear(armorPenetration, weapon.MeleeArmorPenetration);
                w.Log1p(dps, weapon.MeleeDps);
                return;
            }

            w.Linear(burstShots, weapon.BurstShots);
            w.Ticks(burstInterval, weapon.BurstIntervalTicks);
            w.Log1p(damage, weapon.Damage);
            w.Linear(armorPenetration, weapon.ArmorPenetration);
            w.Log1p(dps, weapon.RangedDps);
            w.Linear(stoppingPower, weapon.StoppingPower);
            w.Linear(explosionRadius, weapon.ExplosionRadius);
            w.Flag(targetsCells, weapon.CanTargetLocations);
            w.Linear(accuracyTouch, weapon.AccuracyTouch);
            w.Linear(accuracyShort, weapon.AccuracyShort);
            w.Linear(accuracyMedium, weapon.AccuracyMedium);
            w.Linear(accuracyLong, weapon.AccuracyLong);
        }
    }
}

using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using Verse;

namespace SmarterCombatAI.Observation.Families
{
    /// <summary>Additional enemy inputs in v4_dlc and v4_ce_dlc. Older models keep their original layout.</summary>
    internal sealed class NativeAttackFields
    {
        // JobGiver_NociosphereSkip limits actual jumps to 19.9 cells. EntitySkip's verb allows 99.9.
        private const float NociosphereSkipRadius = 19.9f;
        private readonly FieldSlot mounted;
        private readonly FieldSlot mountedRange;
        private readonly FieldSlot mountedDamage;
        private readonly FieldSlot mountedPenetration;
        private readonly FieldSlot mountedDps;
        private readonly FieldSlot mountedHitChance;
        private readonly FieldSlot innateShot;
        private readonly FieldSlot innateCooldown;
        private readonly FieldSlot innateRange;
        private readonly FieldSlot innateDamage;
        private readonly FieldSlot innatePenetration;
        private readonly FieldSlot innateRadius;
        private readonly FieldSlot innateOverhead;
        private readonly FieldSlot consumeRange;
        private readonly FieldSlot consumeCooldown;
        private readonly FieldSlot consumeBodyEligible;
        private readonly FieldSlot digesting;
        private readonly FieldSlot digestingAlly;
        private readonly FieldSlot shambler;
        private readonly FieldSlot ghoul;
        private readonly FieldSlot attackCrawling;
        private readonly FieldSlot crawling;
        private readonly FieldSlot airborne;
        private readonly FieldSlot hypnotizing;
        private readonly FieldSlot hypnotizingAlly;
        private readonly FieldSlot sprayRange;
        private readonly FieldSlot sprayCooldown;
        private readonly FieldSlot teleportRange;
        private readonly FieldSlot roarRange;
        private readonly FieldSlot pulseRange;
        private readonly FieldSlot carrierReserve;
        private readonly FieldSlot carrierReady;
        private readonly FieldSlot resurrectCharges;
        private readonly FieldSlot resurrectCooldown;
        private readonly FieldSlot resurrectRange;
        private readonly FieldSlot resurrectRadius;
        private readonly FieldSlot resurrecting;
        private readonly FieldSlot deathRefusalUses;

        public NativeAttackFields(FamilyBinding f)
        {
            mounted = f.Flag("mounted_gun");
            mountedRange = f.Linear("mounted_range");
            mountedDamage = f.Log1p("mounted_damage");
            mountedPenetration = f.Linear("mounted_armor_penetration");
            mountedDps = f.Log1p("mounted_dps");
            mountedHitChance = f.Linear("mounted_hit_chance");
            innateShot = f.Flag("innate_shot");
            innateCooldown = f.Ticks("innate_cooldown");
            innateRange = f.Linear("innate_range");
            innateDamage = f.Log1p("innate_damage");
            innatePenetration = f.Linear("innate_armor_penetration");
            innateRadius = f.Linear("innate_radius");
            innateOverhead = f.Flag("innate_overhead");
            consumeRange = f.Linear("consume_range");
            consumeCooldown = f.Ticks("consume_cooldown");
            consumeBodyEligible = f.Flag("consume_body_eligible");
            digesting = f.Flag("digesting");
            digestingAlly = f.Flag("digesting_ally");
            shambler = f.Flag("shambler");
            ghoul = f.Flag("ghoul");
            attackCrawling = f.Flag("can_attack_crawling");
            crawling = f.Flag("crawling");
            airborne = f.Flag("airborne");
            hypnotizing = f.Flag("hypnotizing");
            hypnotizingAlly = f.Flag("hypnotizing_ally");
            sprayRange = f.Linear("spray_range");
            sprayCooldown = f.Ticks("spray_cooldown");
            teleportRange = f.Linear("entity_skip_range");
            roarRange = f.Linear("roar_range");
            pulseRange = f.Linear("pulse_range");
            carrierReserve = f.Linear("carrier_reserve");
            carrierReady = f.Linear("carrier_ready");
            resurrectCharges = f.Linear("resurrect_charges");
            resurrectCooldown = f.Ticks("resurrect_cooldown");
            resurrectRange = f.Linear("resurrect_range");
            resurrectRadius = f.Linear("resurrect_radius");
            resurrecting = f.Flag("resurrecting");
            deathRefusalUses = f.Linear("death_refusal_uses");
        }

        public void Write(RowWriter w, Pawn observer, Pawn enemy, in WeaponSummary gun, float hitChance)
        {
            if (!mounted.Present)
                return;

            w.Flag(mounted, gun.Ranged);
            w.Linear(mountedRange, gun.Range);
            w.Log1p(mountedDamage, gun.Damage);
            w.Linear(mountedPenetration, gun.ArmorPenetration);
            w.Log1p(mountedDps, gun.RangedDps);
            w.Linear(mountedHitChance, hitChance);
            w.Flag(shambler, enemy.IsShambler);
            w.Flag(ghoul, enemy.IsGhoul);
            w.Flag(attackCrawling, enemy.CanAttackWhileCrawling);
            w.Flag(crawling, enemy.Crawling);
            w.Flag(airborne, enemy.Flying);
            var refusal = enemy.health.hediffSet.GetFirstHediff<Hediff_DeathRefusal>();
            w.Linear(deathRefusalUses, refusal?.UsesLeft ?? 0);
            Pawn held = enemy.CurJobDef == JobDefOf.RevenantAttack ? enemy.CurJob?.targetA.Pawn : null;
            bool inTrance = held?.stances?.stunner.Hypnotized == true;
            w.Flag(hypnotizing, inTrance);
            w.Flag(hypnotizingAlly, inTrance && Coverage.OwnSide(held, observer.Faction));
            var devourer = enemy.TryGetComp<CompDevourer>();
            w.Flag(digesting, devourer?.Digesting == true);
            w.Flag(digestingAlly, devourer?.DigestingPawn is Pawn victim && Coverage.OwnSide(victim, observer.Faction));

            if (enemy.IsShambler)
                return;
            WriteMechSupport(w, enemy);
            if (enemy.abilities == null)
                return;
            Ability shot = null;
            ThingDef round = null;
            foreach (Ability ability in enemy.abilities.AllAbilitiesForReading)
            {
                NativeAttack kind = NativeAttacks.KindOf(ability, out ThingDef projectile);
                // Reinforcements count as ready abilities. Mech-specific charges are read in WriteMechSupport.
                if (kind is NativeAttack.None or NativeAttack.Reinforcement)
                    continue;

                float range = ability.verb.EffectiveRange;
                switch (kind)
                {
                    case NativeAttack.Shot:
                    case NativeAttack.Launch:
                        if (shot == null || ability.CooldownTicksRemaining < shot.CooldownTicksRemaining)
                        {
                            shot = ability;
                            round = projectile;
                        }
                        break;
                    case NativeAttack.Consume:
                        w.Linear(consumeRange, range);
                        w.Ticks(consumeCooldown, ability.CooldownTicksRemaining);
                        var leap = ability.CompOfType<CompAbilityEffect_ConsumeLeap>();
                        w.Flag(consumeBodyEligible, leap?.props is CompProperties_ConsumeLeap leapProps
                            && observer.BodySize <= leapProps.maxBodySize);
                        break;
                    case NativeAttack.Spray:
                        w.Linear(sprayRange, range);
                        w.Ticks(sprayCooldown, ability.CooldownTicksRemaining);
                        break;
                    case NativeAttack.Teleport:
                        if (enemy.TryGetComp<CompNociosphere>() != null)
                            range = System.Math.Min(range, NociosphereSkipRadius);
                        w.Linear(teleportRange, range);
                        break;
                    case NativeAttack.Roar: w.Linear(roarRange, range); break;
                    case NativeAttack.Pulse: w.Linear(pulseRange, UsableQueries.BlastRadius(ability.def, range)); break;
                }
            }

            w.Flag(innateShot, shot != null);
            if (shot != null)
                WriteShot(w, shot, round);
        }

        private void WriteShot(RowWriter w, Ability shot, ThingDef round)
        {
            Verb verb = shot.verb;
            var hit = WeaponDescriptions.RangedHit(verb, verb.EquipmentSource, round);
            w.Ticks(innateCooldown, shot.CooldownTicksRemaining);
            w.Linear(innateRange, verb.EffectiveRange);
            w.Log1p(innateDamage, hit.Damage);
            float pen = CeDetector.Api?.WeaponOptionPenetration(round, verb.EquipmentSource) ?? hit.Penetration;
            w.Linear(innatePenetration, pen);
            w.Linear(innateRadius, round.projectile.explosionRadius);
            w.Flag(innateOverhead, round.projectile.flyOverhead);
        }

        private void WriteMechSupport(RowWriter w, Pawn enemy)
        {
            var carrier = enemy.TryGetComp<CompMechCarrier>();
            if (carrier != null && carrier.Props.costPerPawn > 0)
            {
                w.Linear(carrierReserve, carrier.IngredientCount / carrier.Props.costPerPawn);
                w.Linear(carrierReady, carrier.CanSpawn ? carrier.MaxCanSpawn : 0);
            }

            if (!ModsConfig.BiotechActive)
                return;
            var ability = enemy.abilities?.GetAbility(AbilityDefOf.ResurrectionMech);
            var revive = ability?.CompOfType<CompAbilityEffect_ResurrectMech>();
            if (revive == null)
                return;
            w.Linear(resurrectCharges, revive.ChargesRemaining);
            w.Ticks(resurrectCooldown, ability.CooldownTicksRemaining);
            w.Linear(resurrectRange, ability.verb.EffectiveRange);
            w.Linear(resurrectRadius, ability.def.EffectRadius);
            w.Flag(resurrecting, ability.Casting);
        }
    }
}

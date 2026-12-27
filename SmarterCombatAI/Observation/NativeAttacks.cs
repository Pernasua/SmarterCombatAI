using RimWorld;
using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.Observation
{
    internal enum NativeAttack
    {
        None,
        Shot,
        Launch,
        Consume,
        Teleport,
        Spray,
        Roar,
        Pulse,
        Reinforcement,
    }

    // RimWorld operates these attacks independently of the model's ordered attack and use slots.
    internal static class NativeAttacks
    {
        public static Verb MountedGun(Pawn pawn)
        {
            var turret = pawn.TryGetComp<CompTurretGun>();
            return turret?.gun != null && !turret.TurretDestroyed ? turret.AttackVerb : null;
        }

        public static Verb Projectile(Pawn pawn)
        {
            if (pawn.abilities == null || pawn.IsShambler)
                return null;

            foreach (Ability ability in pawn.abilities.AllAbilitiesForReading)
            {
                if (KindOf(ability) == NativeAttack.Shot)
                    return ability.verb;
            }

            return null;
        }

        public static NativeAttack KindOf(Ability ability) => KindOf(ability, out _);

        public static NativeAttack KindOf(Ability ability, out ThingDef projectile)
        {
            projectile = null;
            AbilityDef def = ability.def;
            if (def == AbilityDefOf.ResurrectionMech)
                return NativeAttack.Reinforcement;
            if (!def.hostile)
                return NativeAttack.None;

            // JobGiver_NociosphereFight reads the comp's attack list directly, bypassing aiCanUse.
            bool onslaught = !def.aiCanUse && IsOnslaughtAttack(ability);
            if (!def.aiCanUse && !onslaught)
                return NativeAttack.None;

            if (ability.verb is IAbilityVerb && ability.verb is not Verb_CastAbility &&
                ability.verb.verbProps.Ranged && ability.verb.GetProjectile() is { projectile: not null } round)
            {
                projectile = round;
                return NativeAttack.Shot;
            }
            if (ability.verb is Verb_CastAbilityConsumeLeap)
                return NativeAttack.Consume;
            if (ability.verb is Verb_EntitySkip)
                return NativeAttack.Teleport;

            // Insectoids 2 implements its own effects. Cast range and cooldown still come from the live ability.
            if (def == ScaDefOf.VFEI2_ChemfuelSpew || def == ScaDefOf.VFEI2_LargeAcidSpew || def == ScaDefOf.VFEI2_FlameSpew)
                return NativeAttack.Spray;
            if (def == ScaDefOf.VFEI2_CreateSmallBurrow || def == ScaDefOf.VFEI2_CreateMediumBurrow
                || def == ScaDefOf.VFEI2_CreateLargeBurrow)
                return NativeAttack.Reinforcement;

            foreach (AbilityCompProperties effect in def.comps)
            {
                switch (effect)
                {
                    // A cast effect launches its own projectile. It has no primary firing verb.
                    case CompProperties_AbilityLaunchProjectile launch
                        when effect.compClass == typeof(CompAbilityEffect_LaunchProjectile)
                             && launch.projectileDef?.projectile != null:
                        projectile = launch.projectileDef;
                        return NativeAttack.Launch;
                    case CompProperties_AbilityFireSpew when effect.compClass == typeof(CompAbilityEffect_FireSpew):
                    case CompProperties_AbilitySprayLiquid:
                        return NativeAttack.Spray;
                    case CompProperties_AbilityAnimalRoar: return NativeAttack.Roar;
                    case CompProperties_AbilityExplosion: return NativeAttack.Pulse;
                    case CompProperties_AbilityGiveHediffPsychic when onslaught: return NativeAttack.Pulse;
                }
            }

            return NativeAttack.None;
        }

        private static bool IsOnslaughtAttack(Ability ability)
        {
            var sphere = ability.pawn.TryGetComp<CompNociosphere>();
            if (sphere == null)
                return false;

            foreach (var attack in sphere.Props.attacks)
            {
                if (attack.ability == ability.def)
                    return true;
            }
            return false;
        }

        public static int CountReady(Pawn pawn)
        {
            int count = 0;
            if (pawn.RaceProps.IsMechanoid && pawn.TryGetComp<CompMechCarrier>() is { } carrier
                && carrier.Props.costPerPawn > 0 && carrier.CanSpawn)
                count++;
            if (pawn.abilities == null)
                return count;
            foreach (Ability ability in pawn.abilities.AllAbilitiesForReading)
            {
                // Usables already counts orders in the base action set.
                if (Usables.IsCovered(ability.def, UsableSet.Base))
                    continue;
                if (KindOf(ability) == NativeAttack.None)
                    continue;
                if (ability.CanCast && !ability.Casting)
                    count++;
            }

            return count;
        }
    }
}

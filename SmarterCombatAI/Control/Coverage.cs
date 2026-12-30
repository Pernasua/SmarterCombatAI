using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using Verse;

namespace SmarterCombatAI.Control
{
    // Keep the definition that caused a handoff. The race of the pawn carrying it
    // is often unrelated to the ability or weapon that the model cannot see.
    internal readonly record struct CoverageGap(Pawn Pawn, Def Source, string ReasonKey, string Detail = null)
    {
        public string Label => Source.label.NullOrEmpty() ? Source.defName : Source.LabelCap.ToString();
        public string Reason => ReasonKey.Translate();
        public string Origin => Source.modContentPack?.Name ?? "SCAUnknownOrigin".Translate().ToString();
        public string Identifier => Detail == null ? Source.defName : $"{Source.defName} ({Detail})";
        public string Diagnostic => $"{Pawn.LabelShort} #{Pawn.thingIDNumber} ({Pawn.def.defName}), {Origin} / {Identifier}. {Reason}";
    }

    /// <summary>Directing a pawn's jobs and fighting alongside or against it require different information.</summary>
    public static class Coverage
    {
        public static CoverageList List => CoverageList.Embedded;

        private static bool Has(CoverageKind kind, string name) =>
            List.Has(kind, name) || CeDetector.Active && CoverageList.CombatExtended.Has(kind, name);

        /// <summary>Humanlikes are tracked for coverage reporting. Mechs are restricted to combat races in rwsim.</summary>
        public static bool TrackedRace(ThingDef def)
        {
            // Corpse definitions share the pawn's race properties.
            if (def?.category != ThingCategory.Pawn || def.race == null)
            {
                return false;
            }

            return def.race.Humanlike || def.race.IsMechanoid && Has(CoverageKind.Race, def.defName);
        }

        /// <summary>Animals the model can observe as enemies. RimWorld still controls them.</summary>
        public static bool CoveredAnimalRace(ThingDef def)
        {
            if (def?.category != ThingCategory.Pawn || def.race?.Animal != true)
                return false;

            if (def.modContentPack?.IsOfficialMod == true || Has(CoverageKind.ManhunterRace, def.defName))
                return true;

            // Ordinary modded animals use the same live health, armor and melee stats as manhunters.
            // Keep unrecognized special races and animals with additional attacks out of this path.
            return !def.race.Insect && !def.race.Dryad && def.tools?.Count > 0 && def.Verbs.Count == 0;
        }

        // A new humanlike race can use the same body, attack system and job tree
        // as a regular human. Equipment, genes and health effects use live stats.
        private static (string Reason, string Detail)? RaceLimit(ThingDef def)
        {
            if (Has(CoverageKind.Race, def.defName))
                return null;
            if (!def.race.Humanlike)
                return ("SCAGapRace", null);
            if (def.thingClass != typeof(Pawn))
                return ("SCAGapCustomPawn", def.thingClass.FullName);
            if (def.race.body != BodyDefOf.Human)
                return ("SCAGapBody", def.race.body?.defName);
            if (def.race.thinkTreeMain != ThingDefOf.Human.race.thinkTreeMain)
                return ("SCAGapTree", def.race.thinkTreeMain?.defName);
            if (def.Verbs.Count > 0)
                return ("SCAGapRaceAttacks", def.Verbs[0].verbClass?.Name);

            return null;
        }

        internal static bool SupportsRace(ThingDef def) =>
            def.modContentPack?.IsOfficialMod == true || !RaceLimit(def).HasValue;

        // Entities have their own duties and job trees. They can be threats or allies
        // without being candidates for orders from a humanlike or combat mech seat.
        internal static bool ScriptedMutant(Pawn pawn) => pawn.IsMutant &&
            (pawn.mutant.Def == MutantDefOf.Shambler || pawn.mutant.Def == MutantDefOf.Ghoul
                || pawn.mutant.Def == MutantDefOf.AwokenCorpse);

        internal static bool NativeRole(Pawn pawn) =>
            !TrackedRace(pawn.def) || ScriptedMutant(pawn) || !pawn.DevelopmentalStage.Adult();

        internal static bool CheckAttacks(Pawn pawn) => NativeRole(pawn) || ControlGap(pawn).HasValue;

        internal static CoverageGap? ControlGap(Pawn pawn)
        {
            ThingDef def = pawn.def;
            if (pawn.IsMutant && !ScriptedMutant(pawn))
                return new CoverageGap(pawn, pawn.mutant.Def, "SCAGapMutant");
            if (def.modContentPack?.IsOfficialMod != true && RaceLimit(def) is { } limit && !CoveredAnimalRace(def))
                return new CoverageGap(pawn, def, limit.Reason, limit.Detail);

            return null;
        }

        // A later XML patch can remove the component or replace the active tree.
        // The director already checks both before considering the pawn for control.
        internal static CoverageGap? HookGap(Pawn pawn)
        {
            if (pawn.GetComp<CompBrainPawn>() == null)
                return new CoverageGap(pawn, pawn.def, "SCAGapComponent", nameof(CompBrainPawn));
            var tree = pawn.thinker?.MainThinkTree;
            if (!ThinkNode_ConditionalBrainControlled.Supports(tree))
                return new CoverageGap(pawn, (Def)tree ?? pawn.def, "SCAUnsupportedTree");

            return null;
        }

        public static string GapOf(Pawn pawn) => ControlGap(pawn)?.Diagnostic ?? "";

        // Being too young for automatic control does not prevent the model from
        // reading a combatant's normal equipment and stats.
        internal static CoverageGap? ObservationGap(Pawn pawn)
        {
            Thing weapon = pawn.equipment?.Primary;
            if (pawn.IsMutant)
            {
                // Shamblers replace the original pawn's attacks, even on a dead gorehulk.
                if (pawn.mutant.Def == MutantDefOf.Shambler)
                    return null;
                if (!ScriptedMutant(pawn))
                    return new CoverageGap(pawn, pawn.mutant.Def, "SCAGapMutantAttack");
            }

            if (pawn.def.thingClass != typeof(Pawn))
                return new CoverageGap(pawn, pawn.def, "SCAGapCustomPawn", pawn.def.thingClass.FullName);

            IDecisionSource activeSource = BrainDirector.SourceOverride ?? BrainDirector.Instance?.Source ?? ModelHost.Source;
            bool supportsNativeAttacks = activeSource?.SupportsNativeAttacks
                ?? (ModelHost.Model?.Schema.SupportsNativeAttacks ?? false);

            if (!supportsNativeAttacks && NativeAttacks.MountedGun(pawn) != null)
                return new CoverageGap(pawn, pawn.def, "SCAGapInnate", pawn.TryGetComp<CompTurretGun>()?.Props.turretDef?.defName);

            if (pawn.abilities != null)
            {
                UsableSet set = (activeSource as ModelDecisionSource)?.UsableSet ?? ModelHost.Source?.UsableSet ?? UsableSet.V4;
                foreach (Ability ability in pawn.abilities.AllAbilitiesForReading)
                {
                    AbilityDef def = ability.def;
                    NativeAttack nativeKind = NativeAttacks.KindOf(ability);
                    bool aiCanUse = def.aiCanUse || nativeKind != NativeAttack.None;
                    if (List.MissingAttack(def.defName, set, def.hostile, aiCanUse, supportsNativeAttacks && nativeKind != NativeAttack.None))
                        return new CoverageGap(pawn, def, "SCAGapAbility");
                }
            }

            return WeaponGap(pawn, weapon);
        }

        private static CoverageGap? WeaponGap(Pawn pawn, Thing weapon)
        {
            Verb shot = PawnReader.RangedVerb(pawn);
            foreach (VerbProperties verb in pawn.def.Verbs)
            {
                if (!verb.IsMeleeAttack && (weapon != null || shot == null))
                    return new CoverageGap(pawn, verb.defaultProjectile ?? pawn.def, "SCAGapInnate", verb.verbClass?.Name);
            }

            if (shot == null)
            {
                if (weapon != null && !weapon.def.IsMeleeWeapon)
                    return new CoverageGap(pawn, weapon.def, "SCAGapWeapon");
                if (pawn.def.modContentPack?.IsOfficialMod == true || pawn.kindDef.canMeleeAttack && (pawn.def.tools?.Count > 0 || weapon != null))
                    return null;
                return new CoverageGap(pawn, pawn.kindDef, "SCAGapNoAttack");
            }

            ThingDef source = weapon?.def ?? pawn.def;

            // A mod can replace the primary verb's properties on the instance.
            // Count the ranged attacks rather than comparing object identity.
            int shots = 0;
            foreach (VerbProperties verb in source.Verbs)
            {
                if (!verb.Ranged)
                    continue;
                shots++;
                if (shots > 1)
                    return new CoverageGap(pawn, source, "SCAGapSecondAttack", verb.defaultProjectile?.defName ?? verb.verbClass?.Name);
            }

            ThingDef round = shot.GetProjectile();
            if (round?.projectile?.flyOverhead == true)
                return new CoverageGap(pawn, source, "SCAGapOverhead", round.defName);
            if (round?.projectile == null && shot is not (Verb_ShootBeam or Verb_SpewFire))
                return new CoverageGap(pawn, source, "SCAGapWeapon", shot.GetType().Name);

            return null;
        }

        public static bool OwnSide(Pawn pawn, Faction side)
        {
            Faction faction = pawn.Faction;
            return faction != null && (faction == side || faction.RelationKindWith(side) == FactionRelationKind.Ally);
        }

        internal static CoverageGap? EnemyGap(Pawn pawn, Faction side, int tick, int memory)
        {
            if (!CombatSense.IsActiveHostileCombatant(pawn, side, tick, memory)
                || !DecisionContext.CanBeEnemy(pawn, tick, memory))
                return null;

            return ObservationGap(pawn);
        }

        internal static CoverageGap? AllyGap(Pawn pawn, Faction side, int tick, int memory)
        {
            if (!pawn.Spawned || !OwnSide(pawn, side) || !DecisionContext.CanBeTeammate(pawn, tick, memory)
                || !CombatSense.Engaged(pawn, tick, memory))
                return null;
            return ObservationGap(pawn);
        }

        public static string Report() => CoverageReport.Build();
    }
}

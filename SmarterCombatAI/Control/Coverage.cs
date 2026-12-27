using System.Collections.Generic;
using System.Linq;
using System.Text;
using LudeonTK;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// A pawn needs a supported race and life stage. Equipment and passive effects feed the
    /// observation through live stats. Usables filters actions the model cannot represent.
    /// An unsupported combatant can still affect the whole fight (see CombatMap.FindFightGap).
    /// </summary>
    public static class Coverage
    {
        private static readonly Dictionary<ThingDef, string> RaceGapCache = new Dictionary<ThingDef, string>();
        private static readonly Dictionary<ThingDef, bool> TrackedRaceCache = new Dictionary<ThingDef, bool>();
        private static bool trackedRaceCacheCe;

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

            if (def.race.Humanlike)
            {
                return true;
            }

            if (!def.race.IsMechanoid)
            {
                return false;
            }

            bool ce = CeDetector.Active;
            if (trackedRaceCacheCe != ce)
            {
                TrackedRaceCache.Clear();
                trackedRaceCacheCe = ce;
            }

            if (TrackedRaceCache.TryGetValue(def, out bool cached))
            {
                return cached;
            }

            bool tracked = Has(CoverageKind.Race, def.defName);
            TrackedRaceCache[def] = tracked;
            return tracked;
        }

        /// <summary>Animals the model can observe as enemies. RimWorld still controls them.</summary>
        public static bool CoveredAnimalRace(ThingDef def)
        {
            if (def?.category != ThingCategory.Pawn || def.race?.Animal != true)
                return false;

            if (Has(CoverageKind.ManhunterRace, def.defName))
                return true;

            // Ordinary modded animals use the same live health, armor and melee stats as manhunters.
            // Keep unrecognized special races and animals with additional attacks out of this path.
            return !def.race.Insect && !def.race.Dryad && def.tools?.Count > 0 && def.Verbs.Count == 0;
        }

        /// <summary>
        /// Cache the result for tracked pawns between coverage checks.
        /// </summary>
        public static string CachedGapOf(Pawn pawn, int tick, int recheckTicks)
        {
            if (!TrackedRace(pawn.def))
            {
                return GapOf(pawn);
            }

            BrainPawnState state = pawn?.GetComp<CompBrainPawn>()?.State;
            if (state == null)
            {
                return GapOf(pawn);
            }

            if (state.CoverageTick < 0 || tick < state.CoverageTick || tick - state.CoverageTick >= recheckTicks)
            {
                state.CoverageGap = GapOf(pawn);
                state.CoverageTick = tick;
            }

            return state.CoverageGap;
        }

        /// <summary>The first thing about the pawn outside the simulator's coverage, or "" when it is covered.</summary>
        public static string GapOf(Pawn pawn)
        {
            if (!Has(CoverageKind.Race, pawn.def.defName) && !CoveredAnimalRace(pawn.def))
            {
                return RaceGap(pawn);
            }

            if (pawn.IsMutant)
            {
                return "SCAGapMutant".Translate(pawn.mutant.Def?.defName ?? pawn.def.defName);
            }

            if (pawn.RaceProps.Humanlike && !pawn.DevelopmentalStage.Adult())
            {
                return "SCAGapNotAdult".Translate();
            }

            return "";
        }

        // Observation does not give the brain control of this pawn's jobs or abilities.
        internal static bool CanObserveNative(Pawn pawn)
        {
            var weapon = pawn.equipment?.Primary;
            if (pawn.IsMutant)
            {
                // JobGiver_ShamblerFight disables inherited abilities, including a gorehulk's spine attack.
                if (pawn.mutant.Def == MutantDefOf.Shambler)
                    return weapon == null && pawn.mutant.Def.tools?.Count > 0;

                if (!pawn.IsGhoul)
                    return false;
            }

            if (pawn.RaceProps.Humanlike && !pawn.DevelopmentalStage.Adult())
                return false;

            // Custom pawn classes (e.g. vehicles), secondary guns and special attacks need their own inputs.
            if (pawn.def.thingClass != typeof(Pawn) || pawn.def.Verbs.Count != 0
                || pawn.TryGetComp<CompTurretGun>() != null || pawn.TryGetComp<CompRevenant>() != null
                || pawn.abilities?.AllAbilitiesForReading.Exists(UnsupportedAttack) == true)
                return false;

            if (weapon == null || weapon.def.IsMeleeWeapon)
                return pawn.kindDef.canMeleeAttack && (pawn.def.tools?.Count > 0 || weapon != null);

            if (weapon.def.Verbs.Count != 1)
                return false;

            Verb shot = pawn.equipment.PrimaryEq?.PrimaryVerb;
            return shot?.verbProps.LaunchesProjectile == true
                && shot.GetProjectile()?.projectile is { flyOverhead: false };
        }

        private static bool UnsupportedAttack(Ability ability)
        {
            AbilityDef def = ability.def;
            return (def.hostile || def.targetRequired)
                && !Usables.IsCovered(def, ModelHost.Source?.UsableSet ?? UsableSet.V4);
        }

        /// <summary>Whether the pawn is on the side's own team: its faction, or a faction allied to it.</summary>
        public static bool OwnSide(Pawn pawn, Faction side)
        {
            Faction faction = pawn.Faction;
            return faction != null && (faction == side || faction.RelationKindWith(side) == FactionRelationKind.Ally);
        }

        // Some native enemies can be observed but don't qualify for a teammate row.
        internal static bool IsUnsupportedAlly(Pawn pawn, Faction side, int tick, int memory) =>
            OwnSide(pawn, side) && CombatSense.Engaged(pawn, tick, memory)
            && !(DecisionContext.CanBeTeammate(pawn) && CanObserveNative(pawn));

        /// <summary>A race outside coverage: what kind of pawn it is, and its def.</summary>
        public static string RaceGap(Pawn pawn)
        {
            ThingDef def = pawn.def;
            if (RaceGapCache.TryGetValue(def, out string cached))
            {
                return cached;
            }

            RaceProperties race = pawn.RaceProps;
            string key = "SCAGapRace";
            if (race.Humanlike)
                key = "SCAGapHumanlike";
            else if (race.IsMechanoid)
                key = "SCAGapMechanoid";
            else if (race.IsAnomalyEntity)
                key = "SCAGapEntity";
            else if (race.Insect)
                key = "SCAGapInsect";
            else if (race.Animal)
                key = "SCAGapAnimal";

            string text = key.Translate(def.defName);
            RaceGapCache[def] = text;
            return text;
        }

        /// <summary>
        /// The coverage report: the loaded defs outside the simulator's coverage by kind, the counts
        /// covered, each tracked combat pawn on the current map with its seat and gap, and each side's
        /// fight there with the uncovered pawns hostile to it.
        /// </summary>
        public static string Report()
        {
            CoverageList known = List;
            var text = new StringBuilder();
            text.AppendLine("Smarter Combat AI coverage report");
            text.AppendLine("Simulator pack: game " + known.Meta("game_version") + ", source hash " + known.Meta("source_hash"));
            var races = DefDatabase<ThingDef>.AllDefs.Where(d => d.category == ThingCategory.Pawn && d.race != null);
            Section(text, "Humanlike races", races.Where(d => d.race.Humanlike), d => Has(CoverageKind.Race, d.defName));
            Section(text, "Mechanoid races", races.Where(d => d.race.IsMechanoid), d => Has(CoverageKind.Race, d.defName));
            Section(text, "Manhunter / animal races", races.Where(d => d.race.Animal), CoveredAnimalRace);
            text.AppendLine("Gear, genes and health effects contribute through live stats. Unknown abilities are skipped.");

            Map map = Find.CurrentMap;
            if (map != null)
            {
                List<Pawn> combatants = map.mapPawns.AllPawnsSpawned.Where(p => TrackedRace(p.def)).ToList();
                text.AppendLine("Tracked combat pawns on the current map:");
                foreach (Pawn pawn in combatants)
                {
                    string gap = GapOf(pawn);
                    text.AppendLine("  " + pawn.LabelShort + " (" + pawn.thingIDNumber + ", " + ControlTable.SeatOf(pawn) + "): "
                                    + (gap.Length == 0 ? "covered" : "uncovered, " + gap));
                }

                text.AppendLine("Fights on the current map: the uncovered enemies of each side, which always send it to the vanilla AI, and the "
                                + "uncovered allies fighting on its team, which do unless the settings let the brain fight beside them "
                                + "(untested: training never had such allies):");
                List<Pawn> uncovered = map.mapPawns.AllPawnsSpawned.Where(p => GapOf(p).Length > 0).ToList();
                int tick = Find.TickManager.TicksGame;
                int memory = SmarterCombatAI.Settings.SmarterCombatAIMod.Settings.EngagementMemoryTicks;
                foreach (Faction faction in combatants.Select(p => p.Faction).Where(f => f != null).Distinct())
                {
                    List<string> enemies = uncovered.Where(p => CombatSense.IsActiveHostileCombatant(p, faction, tick, memory)
                                                              && !CanObserveNative(p))
                        .Select(p => p.LabelShort + " (" + GapOf(p) + ")").ToList();
                    List<string> allies = uncovered.Where(p => IsUnsupportedAlly(p, faction, tick, memory))
                        .Select(p => p.LabelShort + " (" + GapOf(p) + ")").ToList();
                    text.AppendLine("  " + faction.Name + ": enemies " + (enemies.Count == 0 ? "covered" : "uncovered, " + string.Join(", ", enemies))
                                    + "; allies fighting " + (allies.Count == 0 ? "covered" : "uncovered, " + string.Join(", ", allies)));
                }
            }

            return text.ToString();
        }

        [DebugAction("Smarter Combat AI", "Coverage report", allowedGameStates = AllowedGameStates.Playing)]
        private static void LogReport()
        {
            Log.Message(Report());
        }

        private static void Section(StringBuilder text, string title, IEnumerable<ThingDef> races, System.Func<ThingDef, bool> covered)
        {
            List<ThingDef> all = races.ToList();
            List<string> outside = all.Where(d => !covered(d)).Select(d => d.defName).OrderBy(n => n).ToList();
            text.AppendLine(title + ": " + (all.Count - outside.Count) + " covered, " + outside.Count + " uncovered"
                            + (outside.Count > 0 ? ": " + string.Join(", ", outside) : ""));
        }
    }
}

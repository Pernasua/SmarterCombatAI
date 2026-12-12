using System.Collections.Generic;
using System.Linq;
using System.Text;
using LudeonTK;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// Coverage and fallback (DESIGN.md "Coverage and fallback"), for the pawn and for its fight:
    ///   - a pawn whose race, gear, abilities, hediffs or genes name a def the simulator's data
    ///     pack lacks is outside what the brain trained on, and goes to the vanilla AI with the
    ///     reason logged once. So does a mutant or a pawn that is not an adult, which the simulator
    ///     never fields. Gear counts the equipment, the worn apparel and the carried weapons, drugs
    ///     and medicine (what a usable can be). Abilities the simulator knows but does not let the
    ///     brain cast stay hidden from it, as in training, and keep the pawn covered;
    ///   - a fight with an uncovered pawn hostile to a side (an animal, a mechanoid, an entity, or
    ///     a humanlike with uncovered gear) is outside training too, since the observation's enemy
    ///     rows hold every hostile pawn on the map: that side's squads on the map go to the vanilla
    ///     AI, logged once per fight, and come back once no such pawn is left;
    ///   - so is an uncovered pawn fighting on the side's own team (its faction or an allied one):
    ///     unsupported mechanoids or attack animals are no teammate rows, and their shots, blocked
    ///     cells and blows are a fight training never had. The setting "Let the brain fight beside
    ///     uncovered allies (untested)" lets the brain fight on beside them; enemies always count.
    /// </summary>
    public static class Coverage
    {
        private static CoverageList list;
        private static readonly Dictionary<ThingDef, string> RaceGapCache = new Dictionary<ThingDef, string>();
        private static readonly Dictionary<int, AnimalGapEntry> AnimalGapCache = new Dictionary<int, AnimalGapEntry>();

        private struct AnimalGapEntry
        {
            public int Tick;
            public string Gap;
        }

        public static CoverageList List => list ?? (list = CoverageList.LoadEmbedded(typeof(Coverage).Assembly));

        private static bool Has(CoverageKind kind, string name) =>
            List.Has(kind, name) || CeDetector.Active && CoverageList.CombatExtended.Has(kind, name);

        /// <summary>Humanlikes are tracked for coverage reporting. Mechs are restricted to combat races in rwsim.</summary>
        public static bool TrackedRace(ThingDef def) => def.race != null
            && (def.race.Humanlike || def.race.IsMechanoid && Has(CoverageKind.Race, def.defName));

        /// <summary>Vanilla organic animal races covered as hostile manhunter combatants (never brain-driven).</summary>
        public static bool CoveredAnimalRace(ThingDef def) => def.race != null
            && def.race.Animal && Has(CoverageKind.ManhunterRace, def.defName);

        /// <summary>
        /// The pawn's gap, kept on the pawn's control state and checked again every
        /// <paramref name="recheckTicks"/>; a pawn of any other race is outside coverage by its race.
        /// </summary>
        public static string CachedGapOf(Pawn pawn, int tick, int recheckTicks)
        {
            if (!TrackedRace(pawn.def))
            {
                if (!CoveredAnimalRace(pawn.def))
                {
                    return RaceGap(pawn);
                }

                int id = pawn.thingIDNumber;
                if (AnimalGapCache.TryGetValue(id, out AnimalGapEntry cached) && tick >= cached.Tick && tick - cached.Tick < recheckTicks)
                {
                    return cached.Gap;
                }

                if (AnimalGapCache.Count > 2048)
                {
                    AnimalGapCache.Clear();
                }

                string gap = GapOf(pawn);
                AnimalGapCache[id] = new AnimalGapEntry { Tick = tick, Gap = gap };
                return gap;
            }

            BrainPawnState state = pawn.GetComp<CompBrainPawn>()?.State;
            if (state == null)
            {
                return GapOf(pawn);
            }

            if (state.CoverageTick < 0 || tick - state.CoverageTick >= recheckTicks)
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
                return "mutant " + (pawn.mutant?.Def?.defName ?? "");
            }

            if (pawn.RaceProps.Humanlike && !pawn.DevelopmentalStage.Adult())
            {
                return "a pawn that is not an adult";
            }

            if (pawn.equipment != null)
            {
                foreach (ThingWithComps equipment in pawn.equipment.AllEquipmentListForReading)
                {
                    if (!Has(CoverageKind.Thing, equipment.def.defName))
                    {
                        return "equipment " + equipment.def.defName;
                    }
                }
            }

            if (pawn.apparel != null)
            {
                foreach (Apparel apparel in pawn.apparel.WornApparel)
                {
                    if (!Has(CoverageKind.Thing, apparel.def.defName))
                    {
                        return "apparel " + apparel.def.defName;
                    }
                }
            }

            if (pawn.inventory != null)
            {
                ThingOwner<Thing> carried = pawn.inventory.innerContainer;
                for (int i = 0; i < carried.Count; i++)
                {
                    ThingDef def = carried[i].def;
                    if ((def.IsWeapon || def.IsDrug || def.IsMedicine) && !Has(CoverageKind.Thing, def.defName))
                    {
                        return "carried " + def.defName;
                    }
                }
            }

            List<Hediff> hediffs = pawn.health?.hediffSet?.hediffs;
            if (hediffs != null)
            {
                for (int i = 0; i < hediffs.Count; i++)
                {
                    if (!Has(CoverageKind.Hediff, hediffs[i].def.defName))
                    {
                        return "hediff " + hediffs[i].def.defName;
                    }
                }
            }

            if (pawn.abilities != null)
            {
                foreach (Ability ability in pawn.abilities.AllAbilitiesForReading)
                {
                    if (!Has(CoverageKind.Ability, ability.def.defName))
                    {
                        return "ability " + ability.def.defName;
                    }
                }
            }

            if (pawn.genes != null)
            {
                foreach (Gene gene in pawn.genes.GenesListForReading)
                {
                    if (!Has(CoverageKind.Gene, gene.def.defName))
                    {
                        return "gene " + gene.def.defName;
                    }
                }
            }

            return "";
        }

        /// <summary>Whether the pawn is on the side's own team: its faction, or a faction allied to it.</summary>
        public static bool OwnSide(Pawn pawn, Faction side)
        {
            Faction faction = pawn.Faction;
            return faction != null && (faction == side || faction.RelationKindWith(side) == FactionRelationKind.Ally);
        }

        /// <summary>A race outside coverage: what kind of pawn it is, and its def.</summary>
        public static string RaceGap(Pawn pawn)
        {
            ThingDef def = pawn.def;
            if (RaceGapCache.TryGetValue(def, out string cached))
            {
                return cached;
            }

            RaceProperties race = pawn.RaceProps;
            string kind = race.Humanlike ? "humanlike race" : race.IsMechanoid ? "mechanoid" : race.IsAnomalyEntity ? "entity"
                : race.Insect ? "insect" : race.Animal ? "animal" : "race";
            string text = kind + " " + def.defName;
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
            Section(text, "Humanlike races", DefDatabase<ThingDef>.AllDefs.Where(d => d.race != null && d.race.Humanlike).Select(d => d.defName),
                n => Has(CoverageKind.Race, n));
            Section(text, "Mechanoid races", DefDatabase<ThingDef>.AllDefs.Where(d => d.race?.IsMechanoid == true).Select(d => d.defName),
                n => Has(CoverageKind.Race, n));
            Section(text, "Manhunter / animal races", DefDatabase<ThingDef>.AllDefs.Where(d => d.race?.Animal == true).Select(d => d.defName),
                n => Has(CoverageKind.ManhunterRace, n));
            Section(text, "Weapons", DefDatabase<ThingDef>.AllDefs.Where(d => d.IsWeapon).Select(d => d.defName), n => Has(CoverageKind.Thing, n));
            Section(text, "Apparel", DefDatabase<ThingDef>.AllDefs.Where(d => d.IsApparel).Select(d => d.defName), n => Has(CoverageKind.Thing, n));
            Section(text, "Drugs and medicine", DefDatabase<ThingDef>.AllDefs.Where(d => d.IsDrug || d.IsMedicine).Select(d => d.defName),
                n => Has(CoverageKind.Thing, n));
            Section(text, "Abilities", DefDatabase<AbilityDef>.AllDefs.Select(d => d.defName), n => Has(CoverageKind.Ability, n));
            Section(text, "Hediffs", DefDatabase<HediffDef>.AllDefs.Select(d => d.defName), n => Has(CoverageKind.Hediff, n));
            Section(text, "Genes", DefDatabase<GeneDef>.AllDefs.Select(d => d.defName), n => Has(CoverageKind.Gene, n));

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
                    List<string> enemies = uncovered.Where(p => CombatSense.IsActiveHostileCombatant(p, faction, tick, memory))
                        .Select(p => p.LabelShort + " (" + GapOf(p) + ")").ToList();
                    List<string> allies = uncovered.Where(p => OwnSide(p, faction) && CombatSense.Engaged(p, tick, memory))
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

        private static void Section(StringBuilder text, string title, IEnumerable<string> names, System.Func<string, bool> covered)
        {
            List<string> all = names.Distinct().OrderBy(n => n).ToList();
            List<string> outside = all.Where(n => !covered(n)).ToList();
            text.AppendLine(title + ": " + (all.Count - outside.Count) + " covered, " + outside.Count + " uncovered"
                            + (outside.Count > 0 ? ": " + string.Join(", ", outside) : ""));
        }
    }
}

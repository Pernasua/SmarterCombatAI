using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using SmarterCombatAI.Observation.Families;
using SmarterCombatAI.Replay;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>Shares one snapshot per pawn between decisions made before the next order is applied.</summary>
    internal sealed class PawnTickCache
    {
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "reservedDestinations")]
        private static extern ref readonly Dictionary<Faction, PawnDestinationReservationManager.PawnDestinationSet> ReservedDestinations(PawnDestinationReservationManager manager);

        private readonly Dictionary<int, int> indexById = new Dictionary<int, int>(64);
        private readonly Dictionary<Thing, WeaponValues> weapons = new(ReferenceEqualityComparer.Instance);
        private PawnSnapshot[] slots = new PawnSnapshot[64];
        private int count;
        private Map map;
        private int tick = -1;
        private bool batchActive;
        private bool mapHasFire;
        private bool mapFireChecked;
        private bool mapHasInterceptors;
        private bool mapInterceptorsChecked;

        public bool BatchActive => batchActive;

        public PawnStatsCache Stats { get; } = new PawnStatsCache();

        public HazardScan Hazards { get; } = new();

        // Per-map, per-tick pre-read summary of AllPawnsSpawned for DecisionContext.CollectPawns
        // and active destination reservations for CandidateStage.Features.
        private readonly List<SpawnedPawnEntry> spawnedPawns = new List<SpawnedPawnEntry>(256);
        private readonly Dictionary<IntVec3, int> activeReservationsByCell = new Dictionary<IntVec3, int>(256);
        private Map spawnedMap;
        private int spawnedTick = -1;

        public void BeginTickBatch(int currentTick)
        {
            // An earlier standalone observation can be from the same tick, before an order changed the map.
            if (!batchActive || tick != currentTick)
            {
                ClearTick();
                tick = currentTick;
            }

            batchActive = true;
        }

        public void EndTickBatch()
        {
            batchActive = false;
            ClearTick();
        }

        public void BeginBuild(Map currentMap, int currentTick)
        {
            if (batchActive && tick == currentTick && map == null)
            {
                map = currentMap;
            }
            else if (!batchActive || map != currentMap || tick != currentTick)
            {
                ClearTick();
                map = currentMap;
                tick = currentTick;
            }

            Stats.Sync(currentMap, currentTick, batchActive);
        }

        public void Clear()
        {
            ClearTick();
            Stats.Clear();
        }

        private void ClearTick()
        {
            for (int i = 0; i < count; i++)
            {
                slots[i] = default;
            }

            count = 0;
            indexById.Clear();
            weapons.Clear();
            Hazards.Clear();
            map = null;
            tick = -1;
            mapHasFire = false;
            mapFireChecked = false;
            mapHasInterceptors = false;
            mapInterceptorsChecked = false;
            spawnedPawns.Clear();
            activeReservationsByCell.Clear();
            spawnedMap = null;
            spawnedTick = -1;
        }

        internal List<SpawnedPawnEntry> GetSpawnedPawns(Map currentMap, int currentTick, int engagementMemoryTicks)
        {
            if (batchActive && spawnedMap == currentMap && spawnedTick == currentTick)
            {
                return spawnedPawns;
            }

            spawnedPawns.Clear();
            activeReservationsByCell.Clear();
            spawnedMap = currentMap;
            spawnedTick = currentTick;
            if (currentMap == null)
            {
                return spawnedPawns;
            }

            CacheReservations(currentMap.pawnDestinationReservationManager);
            IReadOnlyList<Pawn> pawns = currentMap.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn.Spawned && !pawn.Dead)
                    spawnedPawns.Add(new SpawnedPawnEntry(pawn, currentTick, engagementMemoryTicks));
            }

            return spawnedPawns;
        }

        // Read all active destinations once. GetPawnDestinationSetFor creates missing sets on the live map.
        private void CacheReservations(PawnDestinationReservationManager manager)
        {
            foreach (var destinations in ReservedDestinations(manager).Values)
            {
                foreach (var reservation in destinations.list)
                {
                    Pawn claimant = reservation.claimant;
                    if (reservation.obsolete || claimant == null || reservation.job != claimant.CurJob)
                        continue;

                    int id = claimant.thingIDNumber;
                    if (activeReservationsByCell.TryGetValue(reservation.target, out int previous) && previous != id)
                        id = -1; // More than one pawn claims this cell.
                    activeReservationsByCell[reservation.target] = id;
                }
            }
        }

        /// <summary>O(1) per-tick check matching CandidateStage's active reservation rule across all spawned map pawns.</summary>
        internal bool IsActivelyReservedByOther(Map currentMap, int currentTick, IntVec3 cell, Pawn me)
        {
            if (spawnedMap == currentMap && spawnedTick == currentTick)
            {
                return activeReservationsByCell.TryGetValue(cell, out int claimantId) && claimantId != me.thingIDNumber;
            }

            PawnDestinationReservationManager mgr = currentMap.pawnDestinationReservationManager;
            if (mgr.IsReserved(cell, out Pawn claimant) && claimant != null && claimant != me)
            {
                PawnDestinationReservationManager.PawnDestinationReservation recent = mgr.MostRecentReservationFor(claimant);
                if (recent != null && !recent.obsolete && recent.job == claimant.CurJob && recent.target == cell)
                {
                    return true;
                }
            }

            return false;
        }

        public ref PawnSnapshot Get(Pawn pawn, ObservationBuilder builder, bool isSelf)
        {
            int id = pawn.thingIDNumber;
            if (indexById.TryGetValue(id, out int idx))
            {
                if (isSelf && builder.UsesCombatExtended && !slots[idx].HasCeSelf)
                {
                    ref PawnSnapshot existing = ref slots[idx];
                    existing.CeState = CeDetector.Api.PawnState(pawn, existing.PrimarySlot.Verb, true, existing.Armor);
                    existing.HasCeSelf = true;
                }

                return ref slots[idx];
            }

            if (count == slots.Length)
            {
                Array.Resize(ref slots, slots.Length * 2);
            }

            idx = count++;
            indexById[id] = idx;
            ref PawnSnapshot s = ref slots[idx];
            s = default;

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            int hediffCount = hediffs.Count;
            s.Health = PawnReader.Health(pawn);
            s.PrimarySlot = DecisionContext.PrimarySlot(pawn);
            s.Stance = PawnReader.Stance(pawn);

            Stats.Read(pawn, builder.UsesCombatExtended, hediffs, ref s);

            s.ShieldFraction = PawnReader.ShieldFraction(s.Shield, s.ShieldMaxEnergy);
            s.ShieldResetTicks = PawnReader.ShieldResetTicks(s.Shield);
            ThingOwner<Thing> inv = pawn.inventory?.innerContainer;
            s.CarriedCombatDrugs = inv != null && inv.Count > 0 ? PawnReader.CarriedCombatDrugs(pawn) : 0;
            s.Fleeing = PawnReader.Fleeing(pawn);
            s.Berserk = PawnReader.Berserk(pawn);
            if (hediffCount > 0)
            {
                s.Invisible = pawn.IsPsychologicallyInvisible();
                s.DrugBuffTicks = PawnReader.DrugBuffTicksLeft(pawn);
                PawnReader.EffectTicks(pawn, out s.BuffTicks, out s.DebuffTicks);
            }

            s.InSmoke = PawnReader.InSmoke(pawn);
            if (!mapInterceptorsChecked && map != null)
            {
                mapHasInterceptors = map.listerThings.ThingsInGroup(ThingRequestGroup.ProjectileInterceptor).Count > 0;
                mapInterceptorsChecked = true;
            }

            if (mapHasInterceptors)
            {
                PawnReader.ShieldCover(pawn, out s.InsideShieldAny, out s.InsideShieldFriendly, out s.InsideShieldHostile);
            }

            if (!mapFireChecked && map != null)
            {
                mapHasFire = map.listerThings.ThingsOfDef(ThingDefOf.Fire).Count > 0;
                mapFireChecked = true;
            }

            s.OnFire = mapHasFire && pawn.GetAttachment(ThingDefOf.Fire) != null;
            s.AimTarget = PawnReader.AimTarget(pawn);

            if (builder.UsesCombatExtended)
            {
                s.CeState = CeDetector.Api.PawnState(pawn, s.PrimarySlot.Verb, isSelf, s.Armor);
                s.HasCeSelf = isSelf;
            }

            return ref s;
        }

        // Several pawns can evaluate the same dropped weapon or stand before any order runs.
        internal WeaponValues DescribeWeapon(Thing weapon)
        {
            if (!batchActive || LiveCombatReplay.Enabled)
                return WeaponDescriptions.Describe(weapon);

            if (!weapons.TryGetValue(weapon, out WeaponValues values))
            {
                values = WeaponDescriptions.Describe(weapon);
                weapons.Add(weapon, values);
            }
            return values;
        }

        internal WeaponSummary GetWeaponSummary(Pawn pawn, bool combatExtended)
        {
            if (indexById.TryGetValue(pawn.thingIDNumber, out int index))
            {
                return slots[index].Weapon;
            }

            // Preparation runs before the observation builder opens its first frame.
            Stats.Sync(pawn.MapHeld, tick, batchActive);
            return Stats.WeaponForPrep(pawn, combatExtended);
        }

        // Only the observer-independent facts can be shared. RimWorld decides hostility for each pair.
        internal readonly struct SpawnedPawnEntry
        {
            public readonly Pawn Pawn;
            public readonly bool CanBeTeammate;
            public readonly bool CanBeEnemy;

            public SpawnedPawnEntry(Pawn pawn, int tick, int memory)
            {
                Pawn = pawn;
                CanBeTeammate = DecisionContext.CanBeTeammate(pawn);
                CanBeEnemy = DecisionContext.CanBeEnemy(pawn, tick, memory);
            }
        }
    }

    internal struct PawnSnapshot
    {
        public HealthSummary Health;
        public VerbSlot PrimarySlot;
        public WeaponSummary Weapon;
        public CePenetration CePenetration;
        public ArmorRatings Armor;
        public CeArmorProfile CeArmor;
        public CePawnValues CeState;
        public bool HasCeSelf;
        public StanceState Stance;
        public CompShield Shield;
        public float ShieldMaxEnergy;
        public float ShieldFraction;
        public int ShieldResetTicks;
        public int CarriedCombatDrugs;
        public bool Fleeing;
        public bool Invisible;
        public int DrugBuffTicks;
        public bool Berserk;
        public bool InSmoke;
        public int BuffTicks;
        public int DebuffTicks;
        public bool InsideShieldAny;
        public bool InsideShieldFriendly;
        public bool InsideShieldHostile;
        public PsychicState Psychic;
        public PawnReader.DownStats DownStats;
        public bool OnFire;
        public Thing AimTarget;
        public int? ReadyAbilities;
        public CellShots.ShooterProfile ShotProfile;
    }
}

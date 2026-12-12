using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using SmarterCombatAI.Replay;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Reusable per-pawn observation snapshot shared within one <see cref="ObservationBuilder.Build"/>
    /// call and across decisions in the same tick batch (when no orders are applied between reads).
    /// During live play, slow stats can be reused for up to 30 ticks while the gear and health
    /// fingerprint matches. CE ammunition, firing mode and suppression are read each tick.
    /// </summary>
    internal sealed class PawnTickCache
    {
        private const int StatCacheMaxAgeTicks = 30;
        private const int StatCacheMaxEntries = 1024;

        private readonly Dictionary<int, int> indexById = new Dictionary<int, int>(64);
        private PawnSnapshot[] slots = new PawnSnapshot[64];
        private int count;
        private Map map;
        private int tick = -1;
        private bool batchActive;

        private readonly Dictionary<int, CachedPawnStats> statCache = new Dictionary<int, CachedPawnStats>(256);
        private Map statCacheMap;

        // Per-map, per-tick pre-read summary of AllPawnsSpawned for DecisionContext.CollectPawns.
        private readonly List<SpawnedPawnEntry> spawnedPawns = new List<SpawnedPawnEntry>(256);
        private Map spawnedMap;
        private int spawnedTick = -1;

        public void BeginTickBatch(int currentTick)
        {
            if (tick != currentTick)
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
            if (!batchActive || map != currentMap || tick != currentTick)
            {
                ClearTick();
                map = currentMap;
                tick = currentTick;
            }

            if (statCacheMap != currentMap || statCache.Count > StatCacheMaxEntries)
            {
                statCache.Clear();
                statCacheMap = currentMap;
            }
        }

        public void Clear()
        {
            ClearTick();
            statCache.Clear();
            statCacheMap = null;
        }

        private void ClearTick()
        {
            for (int i = 0; i < count; i++)
            {
                slots[i] = default;
            }

            count = 0;
            indexById.Clear();
            map = null;
            tick = -1;
            spawnedPawns.Clear();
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
            spawnedMap = currentMap;
            spawnedTick = currentTick;
            if (currentMap == null)
            {
                return spawnedPawns;
            }

            IReadOnlyList<Pawn> pawns = currentMap.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other.Dead || !other.Spawned)
                {
                    continue;
                }

                spawnedPawns.Add(new SpawnedPawnEntry
                {
                    Pawn = other,
                    Faction = other.Faction,
                    Downed = other.Downed,
                    TrackedRace = Coverage.TrackedRace(other.def),
                    IsPrisoner = other.IsPrisoner,
                    Fogged = other.Fogged(),
                    Invisible = other.IsPsychologicallyInvisible(),
                    PeacefulNonCombatant = CombatSense.IsPeacefulColonyNonCombatant(other, currentTick, engagementMemoryTicks),
                });
            }

            return spawnedPawns;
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

            s.Health = PawnReader.Health(pawn);
            s.PrimarySlot = DecisionContext.PrimarySlot(pawn);
            s.Stance = PawnReader.Stance(pawn);
            s.Shield = PawnReader.Shield(pawn);
            s.ShieldFraction = PawnReader.ShieldFraction(s.Shield);
            s.ShieldResetTicks = PawnReader.ShieldResetTicks(s.Shield);
            s.CarriedCombatDrugs = PawnReader.CarriedCombatDrugs(pawn);
            s.Fleeing = PawnReader.Fleeing(pawn);
            s.Invisible = pawn.IsPsychologicallyInvisible();
            s.DrugBuffTicks = PawnReader.DrugBuffTicksLeft(pawn);
            s.Berserk = PawnReader.Berserk(pawn);
            s.InSmoke = PawnReader.InSmoke(pawn);
            PawnReader.EffectTicks(pawn, out s.BuffTicks, out s.DebuffTicks);
            PawnReader.ShieldCover(pawn, out s.InsideShieldAny, out s.InsideShieldFriendly, out s.InsideShieldHostile);
            s.OnFire = pawn.GetAttachment(ThingDefOf.Fire) != null;
            s.AimTarget = PawnReader.AimTarget(pawn);

            ReadStats(pawn, builder.UsesCombatExtended, ref s);
            if (builder.UsesCombatExtended)
            {
                s.Weapon = CeDetector.Api.Weapon(s.PrimarySlot.Verb, s.Weapon);
                s.CeState = CeDetector.Api.PawnState(pawn, s.PrimarySlot.Verb, isSelf, s.Armor);
                s.HasCeSelf = isSelf;
            }

            return ref s;
        }

        private void ReadStats(Pawn pawn, bool combatExtended, ref PawnSnapshot snapshot)
        {
            bool cache = batchActive && !LiveCombatReplay.Enabled;
            int id = pawn.thingIDNumber;
            StatFingerprint fingerprint = default;
            CachedPawnStats cached = default;
            if (cache)
            {
                fingerprint = ComputeFingerprint(pawn, snapshot.Health);
                if (statCache.TryGetValue(id, out cached)
                    && tick >= cached.Tick && tick - cached.Tick < StatCacheMaxAgeTicks
                    && cached.Fingerprint.Equals(fingerprint))
                {
                    // A different CE round or fire mode can change a ranged attack without a gear swap.
                    snapshot.Weapon = combatExtended
                        ? PawnReader.Weapon(pawn, cached.Weapon.MeleeDps, cached.Weapon.MeleeArmorPenetration)
                        : cached.Weapon;
                    snapshot.Armor = cached.Armor;
                    snapshot.CeArmor = cached.CeArmor;
                    snapshot.Psychic = ReadDynamicPsychic(pawn, cached.PsychicSensitivity, cached.PsylinkLevel);
                    snapshot.DownStats = BuildDownStats(pawn, snapshot.Shield, cached.CanPainShock,
                        cached.HealthScale, cached.PainFactorProduct, cached.PainShockThreshold);
                    return;
                }
            }

            snapshot.Weapon = PawnReader.Weapon(pawn);
            if (combatExtended)
            {
                snapshot.CeArmor = cached.CeArmor ?? new CeArmorProfile();
                snapshot.Armor = CeDetector.Api.ReadArmor(pawn, pawn.apparel?.WornApparel, snapshot.CeArmor);
            }
            else
            {
                snapshot.Armor = PawnReader.Armor(pawn);
            }

            snapshot.Psychic = PawnReader.Psychic(pawn);
            snapshot.DownStats = PawnReader.ReadDownStats(pawn, snapshot.Shield);
            if (!cache)
            {
                return;
            }

            statCache[id] = new CachedPawnStats
            {
                Tick = tick,
                Fingerprint = fingerprint,
                Weapon = snapshot.Weapon,
                Armor = snapshot.Armor,
                CeArmor = snapshot.CeArmor,
                PsychicSensitivity = snapshot.Psychic.Sensitivity,
                PsylinkLevel = snapshot.Psychic.PsylinkLevel,
                CanPainShock = snapshot.DownStats.CanPainShock,
                HealthScale = snapshot.DownStats.HealthScale,
                PainFactorProduct = snapshot.DownStats.PainFactorProduct,
                PainShockThreshold = snapshot.DownStats.PainShockThreshold,
            };
        }

        public int GetReadyAbilities(ref PawnSnapshot s, Pawn pawn, ObservationBuilder builder)
        {
            if (!s.HasReadyAbilities)
            {
                s.ReadyAbilities = Usables.CountReady(pawn, builder.UsableScratch, builder.UsesCombatExtended);
                s.HasReadyAbilities = true;
            }

            return s.ReadyAbilities;
        }

        private static PsychicState ReadDynamicPsychic(Pawn pawn, float sensitivity, int psylinkLevel)
        {
            var state = new PsychicState();
            Pawn_PsychicEntropyTracker entropy = pawn.psychicEntropy;
            if (entropy == null)
            {
                return state;
            }

            state.Sensitivity = sensitivity;
            state.EntropyFraction = entropy.EntropyRelativeValue;
            state.PsylinkLevel = psylinkLevel;
            if (psylinkLevel > 0)
            {
                state.Psyfocus = UnityEngine.Mathf.Clamp01(entropy.CurrentPsyfocus);
                state.MaxEntropy = entropy.MaxEntropy;
            }

            return state;
        }

        private static PawnReader.DownStats BuildDownStats(Pawn victim, CompShield shield,
            bool canPainShock, float healthScale, float painFactorProduct, float painShockThreshold)
        {
            var stats = new PawnReader.DownStats
            {
                DownedOrDead = victim.Downed || victim.Dead,
            };
            if (stats.DownedOrDead)
            {
                return stats;
            }

            stats.CanPainShock = canPainShock;
            if (canPainShock)
            {
                stats.HealthScale = healthScale;
                stats.PainFactorProduct = painFactorProduct;
                stats.PainShockThreshold = painShockThreshold;
                stats.PainMargin = painShockThreshold - victim.health.hediffSet.PainTotal;
            }

            if (shield != null && PawnReader.ShieldResetTicks(shield) <= 0)
            {
                stats.ShieldActive = true;
                stats.ShieldEnergy = shield.Energy;
                stats.ShieldEnergyLossPerDamage = ((CompProperties_Shield)shield.props).energyLossPerDamage;
            }

            return stats;
        }

        private static StatFingerprint ComputeFingerprint(Pawn pawn, in HealthSummary health)
        {
            Thing primary = pawn.equipment?.Primary;
            int apparelHash = 0;
            List<Apparel> worn = pawn.apparel?.WornApparel;
            if (worn != null)
            {
                apparelHash = worn.Count * 1000003;
                for (int i = 0; i < worn.Count; i++)
                {
                    unchecked
                    {
                        apparelHash = (apparelHash * 31) ^ worn[i].thingIDNumber;
                        apparelHash = (apparelHash * 31) ^ worn[i].HitPoints;
                    }
                }
            }

            return new StatFingerprint
            {
                PrimaryId = primary?.thingIDNumber ?? 0,
                PrimaryHp = primary?.HitPoints ?? 0,
                ApparelHash = apparelHash,
                HediffCount = pawn.health.hediffSet.hediffs.Count,
                SummaryHealthBits = BitConverter.SingleToInt32Bits(health.SummaryHealth),
                PainBits = BitConverter.SingleToInt32Bits(health.Pain),
                MovingBits = BitConverter.SingleToInt32Bits(health.Moving),
                ManipBits = BitConverter.SingleToInt32Bits(health.Manipulation),
                SightBits = BitConverter.SingleToInt32Bits(health.Sight),
                ConscBits = BitConverter.SingleToInt32Bits(health.Consciousness),
                Downed = pawn.Downed,
            };
        }

        internal struct SpawnedPawnEntry
        {
            public Pawn Pawn;
            public Faction Faction;
            public bool Downed;
            public bool TrackedRace;
            public bool IsPrisoner;
            public bool Fogged;
            public bool Invisible;
            public bool PeacefulNonCombatant;
        }

        private struct StatFingerprint : IEquatable<StatFingerprint>
        {
            public int PrimaryId;
            public int PrimaryHp;
            public int ApparelHash;
            public int HediffCount;
            public int SummaryHealthBits;
            public int PainBits;
            public int MovingBits;
            public int ManipBits;
            public int SightBits;
            public int ConscBits;
            public bool Downed;

            public bool Equals(StatFingerprint o) =>
                PrimaryId == o.PrimaryId
                && PrimaryHp == o.PrimaryHp
                && ApparelHash == o.ApparelHash
                && HediffCount == o.HediffCount
                && SummaryHealthBits == o.SummaryHealthBits
                && PainBits == o.PainBits
                && MovingBits == o.MovingBits
                && ManipBits == o.ManipBits
                && SightBits == o.SightBits
                && ConscBits == o.ConscBits
                && Downed == o.Downed;
        }

        private struct CachedPawnStats
        {
            public int Tick;
            public StatFingerprint Fingerprint;
            public WeaponSummary Weapon;
            public ArmorRatings Armor;
            public CeArmorProfile CeArmor;
            public float PsychicSensitivity;
            public int PsylinkLevel;
            public bool CanPainShock;
            public float HealthScale;
            public float PainFactorProduct;
            public float PainShockThreshold;
        }
    }

    internal struct PawnSnapshot
    {
        public HealthSummary Health;
        public VerbSlot PrimarySlot;
        public WeaponSummary Weapon;
        public ArmorRatings Armor;
        public CeArmorProfile CeArmor;
        public CePawnValues CeState;
        public bool HasCeSelf;
        public StanceState Stance;
        public CompShield Shield;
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
        public bool HasReadyAbilities;
        public int ReadyAbilities;
        public CellShots.ShooterProfile ShotProfile;
    }
}

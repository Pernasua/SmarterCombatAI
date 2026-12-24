using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using SmarterCombatAI.Control;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>Each map tracks buildings, explosives and loose weapons independently.</summary>
    internal sealed class MapBuildingCache
    {
        private readonly Map map;

        internal MapBuildingCache(Map map) => this.map = map;

        internal static MapBuildingCache For(Map map) => map.GetComponent<CombatMap>().Buildings;

        private const int MaxAgeTicks = 120;

        private static readonly Dictionary<ThingDef, DefFlags> DefCache = new Dictionary<ThingDef, DefFlags>();

        internal struct CachedStructureEntry
        {
            public Building Building;
            public CompPower PowerComp;
            public PowerRole PowerRole;
            public bool Turret;
            public bool Door;
            public bool Wall;
            public bool PossibleCover;
            public bool PowerOrExplosive;
            public bool HasExposedPowerRole;
        }

        private readonly List<CachedStructureEntry> structureEntries = new(128);
        private readonly HashSet<Building> structureSet = new();
        private readonly List<Building_OutfitStand> outfitStands = new(8);
        private readonly List<Building_Turret> mannableTurrets = new(16);
        private readonly List<Building> explosiveOrBattery = new(16);
        private readonly List<Building> lifespanImpassable = new(16);
        private int cachedBuildingTick = -1;
        private int cachedBuildingCount = -1;
        private bool hasBlockingEdifice;

        private readonly List<Thing> explosiveItems = new(16);
        private int cachedExplosiveTick = -1;

        private readonly List<Thing> orderWeapons = new(32);
        private int cachedWeaponTick = -1;
        private int cachedWeaponCount = -1;

        internal void InvalidateBuildings() => cachedBuildingTick = -1;

        internal static void OnThingGridChanged(Map map, ThingDef def)
        {
            bool explosive = def.category == ThingCategory.Item && FlagsOf(def).ExplosiveItem;
            if (!def.IsWeapon && !explosive)
                return;

            // Some items register before the map components exist.
            MapBuildingCache cache = map.GetComponent<CombatMap>()?.Buildings;
            if (cache == null)
                return;

            if (def.IsWeapon)
                cache.cachedWeaponTick = -1;
            if (explosive)
                cache.cachedExplosiveTick = -1;
        }

        private static bool Fresh(int tick, int cachedTick) =>
            cachedTick >= 0 && tick >= cachedTick && tick - cachedTick < MaxAgeTicks;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsOrderWeaponDef(ThingDef def) => def != null && def.IsWeapon && FlagsOf(def).OrderWeapon;

        private void EnsureBuildingsFresh()
        {
            int tick = Find.TickManager?.TicksGame ?? 0;
            List<Thing> buildings = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
            int count = buildings.Count;
            if (cachedBuildingCount == count && Fresh(tick, cachedBuildingTick))
                return;

            cachedBuildingTick = tick;
            cachedBuildingCount = count;
            structureEntries.Clear();
            structureSet.Clear();
            outfitStands.Clear();
            mannableTurrets.Clear();
            explosiveOrBattery.Clear();
            lifespanImpassable.Clear();
            hasBlockingEdifice = map.listerThings.ThingsInGroup(ThingRequestGroup.Door).Count > 0;

            for (int i = 0; i < count; i++)
            {
                if (!(buildings[i] is Building building) || !building.Spawned || building.Destroyed)
                {
                    continue;
                }

                DefFlags flags = FlagsOf(building.def);
                if (!hasBlockingEdifice && flags.BlockingEdifice)
                {
                    hasBlockingEdifice = true;
                }

                if (flags.StructureCandidate)
                {
                    CompPower powerComp = flags.HasPower ? building.GetComp<CompPower>() : null;
                    PowerRole powerRole = powerComp != null ? PowerTargets.RoleOf(powerComp) : PowerRole.None;
                    bool exposed = flags.IsExposed;
                    if (exposed || powerRole == PowerRole.None)
                    {
                        structureSet.Add(building);
                        structureEntries.Add(new CachedStructureEntry
                        {
                            Building = building,
                            PowerComp = powerComp,
                            PowerRole = powerRole,
                            Turret = flags.Turret,
                            Door = flags.Door && building is Building_Door,
                            Wall = flags.Wall,
                            PossibleCover = flags.PossibleCover,
                            PowerOrExplosive = flags.PowerOrExplosive,
                            HasExposedPowerRole = exposed && powerRole != PowerRole.None,
                        });
                    }
                }

                if (building is Building_OutfitStand stand)
                {
                    outfitStands.Add(stand);
                }

                if (flags.MannableTurret && building is Building_Turret turret)
                {
                    mannableTurrets.Add(turret);
                }

                if (flags.ExplosiveOrBattery)
                {
                    explosiveOrBattery.Add(building);
                }

                if (flags.LifespanImpassable)
                {
                    lifespanImpassable.Add(building);
                }
            }

            // Natural rock walls can also block paths on maps without artificial walls/doors.
            if (!hasBlockingEdifice)
            {
                Building[] edifices = map.edificeGrid.InnerArray;
                for (int i = 0; i < edifices.Length; i++)
                {
                    Building edifice = edifices[i];
                    if (edifice != null && edifice.Spawned
                        && (edifice is Building_Door || edifice.def.passability == Traversability.Impassable || edifice.def.IsFence))
                    {
                        hasBlockingEdifice = true;
                        break;
                    }
                }
            }
        }

        private void EnsureExplosiveItemsFresh()
        {
            int tick = Find.TickManager?.TicksGame ?? 0;
            if (Fresh(tick, cachedExplosiveTick))
                return;

            cachedExplosiveTick = tick;
            explosiveItems.Clear();

            List<Thing> haulables = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
            for (int i = 0; i < haulables.Count; i++)
            {
                Thing item = haulables[i];
                if (item == null || !item.Spawned || item.Destroyed)
                {
                    continue;
                }

                if (item.def.category == ThingCategory.Item && FlagsOf(item.def).ExplosiveItem)
                {
                    explosiveItems.Add(item);
                }
            }
        }

        private void EnsureOrderWeaponsFresh()
        {
            int tick = Find.TickManager?.TicksGame ?? 0;
            List<Thing> weapons = map.listerThings.ThingsInGroup(ThingRequestGroup.Weapon);
            int count = weapons.Count;
            if (cachedWeaponCount == count && Fresh(tick, cachedWeaponTick))
                return;

            cachedWeaponTick = tick;
            cachedWeaponCount = count;
            orderWeapons.Clear();

            for (int i = 0; i < count; i++)
            {
                Thing weapon = weapons[i];
                if (weapon != null && weapon.Spawned && !weapon.Destroyed && IsOrderWeaponDef(weapon.def))
                {
                    orderWeapons.Add(weapon);
                }
            }
        }

        internal List<CachedStructureEntry> StructureEntries()
        {
            EnsureBuildingsFresh();
            return structureEntries;
        }

        internal bool IsCachedStructure(Building building) => structureSet.Contains(building);

        internal List<Building_OutfitStand> OutfitStands()
        {
            EnsureBuildingsFresh();
            return outfitStands;
        }

        internal List<Building_Turret> MannableTurrets()
        {
            EnsureBuildingsFresh();
            return mannableTurrets;
        }

        internal List<Building> ExplosiveOrBatteryBuildings()
        {
            EnsureBuildingsFresh();
            return explosiveOrBattery;
        }

        internal List<Building> LifespanImpassableBuildings()
        {
            EnsureBuildingsFresh();
            return lifespanImpassable;
        }

        internal List<Thing> ExplosiveItems()
        {
            EnsureExplosiveItemsFresh();
            return explosiveItems;
        }

        internal List<Thing> OrderWeapons()
        {
            EnsureOrderWeaponsFresh();
            return orderWeapons;
        }

        internal bool HasBlockingEdifice()
        {
            EnsureBuildingsFresh();
            return hasBlockingEdifice;
        }

        private static DefFlags FlagsOf(ThingDef def)
        {
            if (DefCache.TryGetValue(def, out DefFlags cached))
            {
                return cached;
            }

            bool turret = def.building != null && def.building.IsTurret;
            bool door = def.thingClass != null && typeof(Building_Door).IsAssignableFrom(def.thingClass);
            bool wall = def.passability == Traversability.Impassable && def.IsEdifice() && !turret;
            bool possibleCover = def.passability != Traversability.Impassable && def.fillPercent >= 0.2f;
            bool isExposed = PowerTargets.IsExposed(def);
            bool battery = def.thingClass != null && typeof(Building_Battery).IsAssignableFrom(def.thingClass);
            bool blockingEdifice = def.IsEdifice() && (door || def.passability == Traversability.Impassable || def.IsFence);
            bool powerOrExplosive = false;
            bool hasPower = false;
            bool mannable = false;
            bool hasExplosive = false;
            bool hasLifespan = false;
            bool hasEquippable = false;
            List<CompProperties> comps = def.comps;
            if (comps != null)
            {
                for (int i = 0; i < comps.Count; i++)
                {
                    Type compClass = comps[i]?.compClass;
                    if (compClass == null)
                    {
                        continue;
                    }

                    hasPower |= typeof(CompPower).IsAssignableFrom(compClass);
                    bool isExp = typeof(CompExplosive).IsAssignableFrom(compClass);
                    hasExplosive |= isExp;
                    powerOrExplosive |= typeof(CompPowerTrader).IsAssignableFrom(compClass)
                        || typeof(CompPowerBattery).IsAssignableFrom(compClass)
                        || isExp;
                    mannable |= typeof(CompMannable).IsAssignableFrom(compClass);
                    hasLifespan |= typeof(CompLifespan).IsAssignableFrom(compClass);
                    hasEquippable |= typeof(CompEquippable).IsAssignableFrom(compClass);
                }
            }

            bool isThingWithComps = def.thingClass != null && typeof(ThingWithComps).IsAssignableFrom(def.thingClass);
            var flags = new DefFlags
            {
                StructureCandidate = turret || door || powerOrExplosive || hasPower,
                Turret = turret,
                Door = door,
                Wall = wall,
                PossibleCover = possibleCover,
                PowerOrExplosive = powerOrExplosive,
                IsExposed = isExposed,
                HasPower = hasPower,
                BlockingEdifice = blockingEdifice,
                MannableTurret = turret && mannable,
                ExplosiveOrBattery = hasExplosive || battery,
                LifespanImpassable = hasLifespan && def.passability == Traversability.Impassable,
                ExplosiveItem = def.category == ThingCategory.Item && def.useHitPoints && def.destroyable && hasExplosive,
                OrderWeapon = def.IsWeapon && hasEquippable && isThingWithComps,
            };
            DefCache[def] = flags;
            return flags;
        }

        private struct DefFlags
        {
            public bool StructureCandidate;
            public bool Turret;
            public bool Door;
            public bool Wall;
            public bool PossibleCover;
            public bool PowerOrExplosive;
            public bool IsExposed;
            public bool HasPower;
            public bool BlockingEdifice;
            public bool MannableTurret;
            public bool ExplosiveOrBattery;
            public bool LifespanImpassable;
            public bool ExplosiveItem;
            public bool OrderWeapon;
        }
    }
}

using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SmarterCombatAI.Demos
{
    /// <summary>Stocks the storage furniture in a demo while its map is being built.</summary>
    internal static class DemoStock
    {
        private const float StorageRadius = 6f;
        private const float FurnitureRadius = 3f;

        internal static bool IsStock(ThingDef def) =>
            def.category == ThingCategory.Item && def.EverStorable(willMinifyIfPossible: false)
            && !def.IsWithinCategory(ThingCategoryDefOf.Chunks);

        internal static void Place(Map map, Faction owner, List<(Thing Item, IntVec3 Cell)> stock,
            HashSet<IntVec3> reserved = null)
        {
            if (stock.Count == 0)
                return;

            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            ThingDef shelf = ThingDef.Named("ShelfSmall");
            ThingDef outfitStand = DefDatabase<ThingDef>.GetNamedSilentFail("Building_OutfitStand");

            // Place apparel first so each outfit stand exists before stocking its optional weapon.
            foreach (var (item, cell) in stock)
            {
                if (item is Apparel)
                    PlaceOne(item, cell, map, owner, shelf, outfitStand, reserved);
            }
            foreach (var (item, cell) in stock)
            {
                if (item is not Apparel)
                    PlaceOne(item, cell, map, owner, shelf, outfitStand, reserved);
            }
        }

        private static void PlaceOne(Thing item, IntVec3 origin, Map map, Faction owner, ThingDef shelf,
            ThingDef outfitStand, HashSet<IntVec3> reserved)
        {
            if (item.Spawned && item.Position.GetSlotGroup(map)?.parent is Building_Storage original && original.Accepts(item))
                return;

            Room room = origin.GetRoomOrAdjacent(map);
            if (outfitStand != null && (item is Apparel || item.def.IsWeapon && item.stackCount == 1))
            {
                foreach (IntVec3 cell in NearbyCells(origin, map, room, StorageRadius))
                {
                    foreach (Thing thing in cell.GetThingList(map))
                    {
                        if (thing is Building_OutfitStand stand && TryEquipStand(stand, item))
                            return;
                    }
                }
                if (item is Apparel && outfitStand.building.fixedStorageSettings.AllowedToAccept(item)
                    && AddStorage(outfitStand, item, origin, map, room, owner, reserved)
                    is Building_OutfitStand added && TryEquipStand(added, item))
                {
                    return;
                }
            }

            foreach (IntVec3 cell in NearbyCells(origin, map, room, StorageRadius))
            {
                if (TryFillShelf(item, cell, map))
                    return;
            }
            if (AddStorage(shelf, item, origin, map, room, owner, reserved) is Building_Storage addedShelf
                && TryFillShelf(item, addedShelf.Position, map))
            {
                return;
            }

            // Keep stock available even when no furniture fits near its authored location.
            if (!item.Spawned)
                GenPlace.TryPlaceThing(item, origin, map, ThingPlaceMode.Near);
        }

        internal static bool TryEquipStand(Building_OutfitStand stand, Thing item)
        {
            if (!stand.CanEverStoreThing(item) || !stand.GetStoreSettings().AllowedToAccept(item))
                return false;

            if (item is Apparel apparel)
            {
                if (!stand.HasRoomForApparelOfDef(apparel.def))
                    return false;
                if (apparel.Spawned)
                    apparel.DeSpawn();
                return stand.AddApparel(apparel);
            }

            if (stand.HeldWeapon != null)
                return false;
            if (item.Spawned)
                item.DeSpawn();
            return stand.TryAddHeldWeapon(item);
        }

        private static bool TryFillShelf(Thing item, IntVec3 cell, Map map)
        {
            if (cell.GetSlotGroup(map)?.parent is not Building_Storage shelf
                || !shelf.Accepts(item) || !shelf.GetParentStoreSettings().AllowedToAccept(item)
                || !StoreUtility.IsGoodStoreCell(cell, map, item, carrier: null, faction: null))
            {
                return false;
            }
            if (item.Spawned)
                item.DeSpawn();
            return GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Direct);
        }

        private static Building AddStorage(ThingDef def, Thing item, IntVec3 origin, Map map, Room room, Faction owner,
            HashSet<IntVec3> reserved)
        {
            foreach (IntVec3 cell in NearbyCells(origin, map, room, FurnitureRadius))
            {
                if (reserved?.Contains(cell) == true || !GenSpawn.CanSpawnAt(def, cell, map, canWipeEdifices: false))
                    continue;

                bool occupied = false;
                foreach (Thing other in cell.GetThingList(map))
                {
                    if (other != item && other.def.building?.isPowerConduit != true
                        && other.def.category is ThingCategory.Building or ThingCategory.Item or ThingCategory.Plant or ThingCategory.Pawn)
                    {
                        occupied = true;
                        break;
                    }
                }
                if (occupied)
                    continue;

                var furniture = (Building)ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def));
                if (owner != null && def.CanHaveFaction)
                    furniture.SetFactionDirect(owner);
                if (furniture is Building_OutfitStand stand)
                {
                    ThingFilter filter = stand.GetStoreSettings().filter;
                    filter.SetAllow(ThingCategoryDefOf.ApparelUtility, true);
                    filter.SetAllow(ThingCategoryDefOf.Weapons, true);
                }
                return (Building)GenSpawn.Spawn(furniture, cell, map, def.defaultPlacingRot);
            }
            return null;
        }

        private static IEnumerable<IntVec3> NearbyCells(IntVec3 origin, Map map, Room room, float radius)
        {
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(origin, radius, useCenter: true))
            {
                if (cell.InBounds(map) && cell.GetRoom(map) == room)
                    yield return cell;
            }
        }
    }
}

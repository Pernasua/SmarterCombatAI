using CombatExtended;
using RimWorld;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        public void PrepareDemoLoadout(Pawn pawn)
        {
            // Demo kits bypass PawnWeaponGenerator, where CE normally supplies the pawn's inventory.
            if (Ammo(pawn)?.HasMagazine == true)
                pawn.kindDef.GetModExtension<LoadoutPropertiesExtension>()?.GenerateLoadoutFor(pawn, biocodeWeaponChance: 0f);
        }

        public bool PickupReady(Pawn pawn) => OrderTaker(pawn) && pawn.TryGetComp<CompInventory>() != null;

        public bool CanPickup(Pawn pawn, Thing weapon)
        {
            if (!PickupReady(pawn) || weapon == null || !weapon.Spawned || !weapon.def.alwaysHaulable
                || !pawn.CanReach(weapon, PathEndMode.Touch, Danger.Deadly))
            {
                return false;
            }

            return pawn.TryGetComp<CompInventory>().CanFitInInventory(weapon, out int count) && count > 0;
        }

        public string OrderPickup(Pawn pawn, Thing weapon)
        {
            if (!CanPickup(pawn, weapon)) return "the weapon cannot be picked up into inventory";
            Pickup_Utility.Pickup(pawn, weapon);
            return pawn.CurJobDef == JobDefOf.TakeInventory ? null : "the TakeInventory order was refused";
        }

        public bool CanSwitch(Pawn pawn, Thing weapon) => OrderTaker(pawn)
            && pawn.TryGetComp<CompInventory>() != null && weapon is ThingWithComps
            && pawn.inventory?.innerContainer.Contains(weapon) == true && weapon.TryGetComp<CompEquippable>() != null
            && pawn.equipment != null && !pawn.WorkTagIsDisabled(WorkTags.Violent)
            && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) && EquipmentUtility.CanEquip(weapon, pawn, out _);

        public string OrderSwitch(Pawn pawn, Thing weapon)
        {
            if (!CanSwitch(pawn, weapon)) return "the carried weapon cannot be equipped";
            Thing primary = pawn.equipment.Primary;
            pawn.TryGetComp<CompInventory>().TrySwitchToWeapon((ThingWithComps)weapon);
            Thing equipped = pawn.equipment.Primary;
            return equipped != primary && equipped?.def == weapon.def
                ? null : "Combat Extended refused to equip the carried weapon";
        }

        private static bool OrderTaker(Pawn pawn) =>
            pawn.Spawned && !pawn.Downed && !pawn.Dead && !pawn.InMentalState && !pawn.Deathresting && pawn.RaceProps.Humanlike;
    }
}

using System;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.CombatExtended
{
    internal static class CeWeaponOrders
    {
        private static readonly Type Inventory = CeAccess.TypeNamed("CompInventory");
        private static readonly MethodInfo Fits = CeAccess.Method(Inventory, "CanFitInInventory",
            typeof(Thing), typeof(int).MakeByRefType(), typeof(bool), typeof(bool));
        private static readonly MethodInfo SwitchWeapon = CeAccess.Method(Inventory, "TrySwitchToWeapon", typeof(ThingWithComps), typeof(bool));
        private static readonly MethodInfo Pickup = CeAccess.Method(CeAccess.TypeNamed("Pickup_Utility"), "Pickup",
            typeof(Pawn), typeof(Thing));

        internal static bool PickupReady(Pawn pawn) => Pickup != null && OrderTaker(pawn) && CeAccess.Comp(pawn, Inventory) != null;

        internal static bool CanPickup(Pawn pawn, Thing weapon)
        {
            if (!PickupReady(pawn) || weapon == null || !weapon.Spawned || !weapon.def.alwaysHaulable
                || !pawn.CanReach(weapon, PathEndMode.Touch, Danger.Deadly))
            {
                return false;
            }

            object[] args = { weapon, 0, false, false };
            return Fits?.Invoke(CeAccess.Comp(pawn, Inventory), args) is true && (int)args[1] > 0;
        }

        internal static string OrderPickup(Pawn pawn, Thing weapon)
        {
            if (!CanPickup(pawn, weapon)) return "the weapon cannot be picked up into inventory";
            Pickup.Invoke(null, new object[] { pawn, weapon });
            return pawn.CurJobDef == JobDefOf.TakeInventory ? null : "the TakeInventory order was refused";
        }

        internal static bool CanSwitch(Pawn pawn, Thing weapon) => SwitchWeapon != null && OrderTaker(pawn)
            && CeAccess.Comp(pawn, Inventory) != null && weapon is ThingWithComps
            && pawn.inventory?.innerContainer.Contains(weapon) == true && weapon.TryGetComp<CompEquippable>() != null
            && pawn.equipment != null && !pawn.WorkTagIsDisabled(WorkTags.Violent)
            && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) && EquipmentUtility.CanEquip(weapon, pawn, out _);

        internal static string OrderSwitch(Pawn pawn, Thing weapon)
        {
            if (!CanSwitch(pawn, weapon)) return "the carried weapon cannot be equipped";
            Thing primary = pawn.equipment.Primary;
            SwitchWeapon.Invoke(CeAccess.Comp(pawn, Inventory), new object[] { weapon, true });
            Thing equipped = pawn.equipment.Primary;
            return equipped != primary && equipped?.def == weapon.def
                ? null : "Combat Extended refused to equip the carried weapon";
        }

        private static bool OrderTaker(Pawn pawn) =>
            pawn.Spawned && !pawn.Downed && !pawn.Dead && !pawn.InMentalState && !pawn.Deathresting && pawn.RaceProps.Humanlike;
    }
}

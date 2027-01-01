using CombatExtended;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Observation;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        public bool TryDescribeCePack(VerbProperties props, out ushort effects, out float effectRadius)
        {
            effects = 0;
            effectRadius = 0f;
            var verbClass = props?.verbClass;
            if (verbClass != typeof(Verb_LaunchProjectileStaticCE) && verbClass != typeof(Verb_ShootCEOneUseStatic))
            {
                return false;
            }

            ThingDef projectile = props.defaultProjectile;
            if (projectile?.projectile == null) return false;

            if (typeof(ProjectileCE_SpawnsThing).IsAssignableFrom(projectile.thingClass))
            {
                return UsableQueries.TryDescribeSpawnedPack(projectile.projectile, out effects, out effectRadius);
            }

            if (projectile.projectile.damageDef == null) return false;

            effects = EffectFamilies.Bit(EffectFamily.Damage);
            effectRadius = projectile.projectile.explosionRadius;
            return true;
        }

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

        public bool CanSwitch(Pawn pawn, Thing weapon) => SwitchRefusal(pawn, weapon) == null;

        private static string SwitchRefusal(Pawn pawn, Thing weapon)
        {
            if (!OrderTaker(pawn) || pawn.equipment == null || pawn.TryGetComp<CompInventory>() == null)
                return "the pawn cannot switch weapons now";

            if (weapon is not ThingWithComps || pawn.inventory?.innerContainer.Contains(weapon) != true
                || weapon.TryGetComp<CompEquippable>() == null)
                return "the weapon is no longer available in inventory";

            // CE stops the current job even when drawing another grenade from the same stack.
            // CanStackWith alone can also match two distinct guns.
            if (weapon.def.stackLimit > 1 && pawn.equipment.Primary?.CanStackWith(weapon) == true)
                return "the pawn already has this stackable weapon equipped";

            // CompAmmoUser.DoOutOfAmmoAction puts an empty gun straight back in inventory.
            var ammo = weapon.TryGetComp<CompAmmoUser>();
            if (ammo?.UseAmmo == true && !ammo.LoadedMagazine && !HasCompatibleRounds(ammo)
                && weapon.def.weaponTags?.Contains("NoSwitch") != true)
                return "the weapon is empty and the pawn has no compatible ammunition";

            if (pawn.WorkTagIsDisabled(WorkTags.Violent)
                || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
                return "the pawn cannot use the carried weapon";

            return EquipmentUtility.CanEquip(weapon, pawn, out _) ? null : "the carried weapon cannot be equipped";
        }

        public string OrderSwitch(Pawn pawn, Thing weapon)
        {
            string refusal = SwitchRefusal(pawn, weapon);
            if (refusal != null) return refusal;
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

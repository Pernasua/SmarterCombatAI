using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CombatExtended;
using CombatExtended.AI;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal sealed partial class CombatExtendedAdapter
    {
        private static CompAmmoUser Ammo(Pawn pawn) => pawn.equipment?.Primary?.TryGetComp<CompAmmoUser>();

        private static int Reserve(CompAmmoUser ammo) => ammo?.CurAmmoSet == null ? 0 : ammo.MagsLeftReadOnly;

        public ThingDef SelectedAmmo(Pawn pawn) => Ammo(pawn)?.SelectedAmmo;

        public bool Reloading(Pawn pawn) => pawn.CurJobDef == CE_JobDefOf.ReloadWeapon;

        public void AppendAmmoOrders(Pawn pawn, List<BrainUsable> output)
        {
            var ammo = Ammo(pawn);
            if (ammo == null) return;
            if (ammo.HasMagazine) output.Add(BrainUsable.OfOrder(UsableKind.Reload));
            List<AmmoLink> ammoTypes = ammo.UseAmmo ? ammo.CurAmmoSet?.ammoTypes : null;
            if (ammoTypes == null) return;

            ThingOwner<Thing> inv = pawn.inventory?.innerContainer;
            if (inv == null || inv.Count == 0) return;
            AmmoDef selected = ammo.SelectedAmmo;
            for (int i = 0; i < ammoTypes.Count; i++)
            {
                AmmoDef def = ammoTypes[i].ammo;
                if (def != null && def != selected && inv.Contains(def))
                {
                    output.Add(new BrainUsable { Kind = UsableKind.SwitchAmmo, Ammo = def });
                }
            }
        }

        // Match CE's same-tick guard without calling TryStartReload while building the action mask.
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastReloadJobTick")]
        private static extern ref readonly int LastReloadTick(CompAmmoUser ammo);

        public bool AmmoReady(Pawn pawn, BrainUsable usable)
        {
            var ammo = Ammo(pawn);
            if (ammo == null || !pawn.Spawned || pawn.Downed || pawn.Dead || Reloading(pawn)
                || pawn.jobs.curDriver is IJobDriver_Tactical || ammo.Wielder != pawn)
            {
                return false;
            }

            bool switching = usable.Kind == UsableKind.SwitchAmmo;
            if (switching && !CanSwitchTo(pawn, ammo, usable.Ammo)) return false;

            // Weapons without a magazine switch ammunition without starting a reload job.
            if (!ammo.HasMagazine) return switching;

            // CE unloads before checking its same-tick guard. Check the proposed selection
            // before changing either the loaded rounds or the player's selection.
            if (LastReloadTick(ammo) == GenTicks.TicksGame) return false;
            ThingDef selected = switching ? usable.Ammo : ammo.SelectedAmmo;
            if (DebugSettings.godMode && (pawn.IsColonistPlayerControlled || pawn.IsColonyMech)
                && selected != ammo.CurrentAmmo)
                return false;
            if (!ammo.UseAmmo) return true;

            if (ammo.LoadedMagazine && ammo.Props.reloadOneAtATime && selected == ammo.CurrentAmmo)
            {
                // A top-up keeps the loaded rounds and needs a matching shell.
                if (ammo.CurMagCount >= ammo.MagSize) return false;
                return switching || ammo.TryFindAmmoInInventory(out _);
            }

            // Other reloads can reuse the rounds CE ejects.
            return switching || ammo.LoadedMagazine || HasCompatibleRounds(ammo);
        }

        private static bool CanSwitchTo(Pawn pawn, CompAmmoUser ammo, ThingDef choice) =>
            ammo.UseAmmo && choice is AmmoDef && choice != ammo.SelectedAmmo
            && pawn.inventory?.innerContainer.Contains(choice) == true
            && FindAmmo(ammo, choice)?.projectile != null;

        private static bool HasCompatibleRounds(CompAmmoUser ammo)
        {
            // On an empty gun CE's TryFindAmmoInInventory can change the selection.
            // Read CE's cached list without allocating a query for every preview.
            var inventory = ammo.CompInventory;
            if (inventory == null) return false;
            foreach (Thing stack in inventory.ammoList)
            {
                if (FindAmmo(ammo, stack.def) != null) return true;
            }
            return false;
        }

        public string OrderAmmo(Pawn pawn, BrainUsable usable)
        {
            if (!AmmoReady(pawn, usable)) return "the weapon cannot reload or switch ammunition now";
            var ammo = Ammo(pawn);
            if (usable.Kind == UsableKind.SwitchAmmo)
            {
                ammo.SelectedAmmo = (AmmoDef)usable.Ammo;
                if (ammo.SelectedAmmo != usable.Ammo) return "Combat Extended refused the ammunition selection";
            }

            if (!ammo.HasMagazine) return null;
            ammo.TryStartReload();
            CeVerbCache.Clear();
            return Reloading(pawn) ? null : "Combat Extended did not start reloading";
        }

        public AbilityRowValues AmmoRow(Pawn pawn, BrainUsable usable)
        {
            var ammo = Ammo(pawn);
            bool reload = usable.Kind == UsableKind.Reload;
            ThingDef projectile = reload ? ammo.SelectedAmmoProjectile : FindAmmo(ammo, usable.Ammo)?.projectile;
            var penetration = RoundPenetration(projectile, ammo.parent);
            int ticks = 0;
            if (ammo.HasMagazine)
            {
                float seconds = ammo.Props.reloadTime;
                if (pawn.equipment.PrimaryEq?.PrimaryVerb?.verbProps is VerbPropertiesCE { useEquipmentStatValues: true })
                    seconds = ammo.parent.GetStatValue(CE_StatDefOf.ReloadTime);
                float factor = ammo.parent.GetStatValue(CE_StatDefOf.CE_RangedWeapon_ReloadFactor);
                float speed = pawn.GetStatValue(CE_StatDefOf.ReloadSpeed);
                if (speed > 0f) ticks = Mathf.CeilToInt(seconds.SecondsToTicks() * factor / speed);
            }

            return new AbilityRowValues
            {
                Ready = AmmoReady(pawn, usable),
                TargetMode = TargetMode.Self,
                WarmupTicks = ticks,
                IsReload = reload,
                IsAmmoSwitch = !reload,
                AltPenetrationSharp = penetration.Sharp,
                AltPenetrationBlunt = penetration.Blunt,
            };
        }

        private static AmmoLink FindAmmo(CompAmmoUser ammo, ThingDef choice)
        {
            List<AmmoLink> ammoTypes = ammo.CurAmmoSet?.ammoTypes;
            if (ammoTypes == null) return null;
            foreach (AmmoLink link in ammoTypes)
            {
                if (link.ammo == choice) return link;
            }
            return null;
        }
    }
}

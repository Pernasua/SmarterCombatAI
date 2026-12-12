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
            if (!ammo.UseAmmo || ammo.CurAmmoSet?.ammoTypes == null) return;

            foreach (var link in ammo.CurAmmoSet.ammoTypes)
            {
                if (link.ammo != null && link.ammo != ammo.SelectedAmmo && HasItem(pawn, link.ammo))
                {
                    output.Add(new BrainUsable { Kind = UsableKind.SwitchAmmo, Ammo = link.ammo });
                }
            }
        }

        // Match CE's same-tick guard without calling TryStartReload while building the action mask.
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastReloadJobTick")]
        private static extern ref int LastReloadTick(CompAmmoUser ammo);

        public bool AmmoReady(Pawn pawn, BrainUsable usable)
        {
            var ammo = Ammo(pawn);
            if (ammo == null || !pawn.Spawned || pawn.Downed || pawn.Dead || Reloading(pawn)
                || pawn.jobs.curDriver is IJobDriver_Tactical || ammo.Wielder != pawn)
            {
                return false;
            }

            if (usable.Kind == UsableKind.SwitchAmmo)
            {
                return ammo.UseAmmo && usable.Ammo is AmmoDef choice && choice != ammo.SelectedAmmo
                    && HasItem(pawn, choice) && ProjectileFor(ammo, choice) != null;
            }

            if (!ammo.HasMagazine || LastReloadTick(ammo) == Find.TickManager.TicksGame) return false;
            if (!ammo.UseAmmo) return true;
            bool oneAtATime = ammo.Props.reloadOneAtATime && ammo.SelectedAmmo == ammo.CurrentAmmo;
            return (!oneAtATime || !ammo.FullMagazine) && (ammo.HasAmmo || !oneAtATime && ammo.CurMagCount > 0);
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
            return Reloading(pawn) ? null : "Combat Extended did not start reloading";
        }

        public AbilityRowValues AmmoRow(Pawn pawn, BrainUsable usable)
        {
            var ammo = Ammo(pawn);
            bool reload = usable.Kind == UsableKind.Reload;
            ThingDef projectile = reload ? ammo.SelectedAmmoProjectile : ProjectileFor(ammo, usable.Ammo);
            var penetration = RoundPenetration(projectile, ammo.parent);
            int ticks = 0;
            if (ammo.HasMagazine)
            {
                float seconds = ammo.Props.reloadTime;
                if (pawn.equipment.PrimaryEq?.PrimaryVerb?.verbProps is VerbPropertiesCE { useEquipmentStatValues: true })
                    seconds = ammo.parent.GetStatValue(CE_StatDefOf.ReloadTime);
                float factor = ammo.parent.GetStatValue(CE_StatDefOf.CE_RangedWeapon_ReloadFactor);
                float speed = pawn.GetStatValue(CE_StatDefOf.ReloadSpeed);
                if (speed > 0f) ticks = Mathf.CeilToInt(Mathf.RoundToInt(seconds * 60f) * factor / speed);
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

        private static ThingDef ProjectileFor(CompAmmoUser ammo, ThingDef choice)
        {
            if (ammo.CurAmmoSet?.ammoTypes == null) return null;
            foreach (var link in ammo.CurAmmoSet.ammoTypes)
            {
                if (link.ammo == choice) return link.projectile;
            }
            return null;
        }

        private static bool HasItem(Pawn pawn, ThingDef choice)
        {
            if (pawn.inventory?.innerContainer == null) return false;
            foreach (Thing item in pawn.inventory.innerContainer)
            {
                if (item.def == choice && item.stackCount > 0) return true;
            }
            return false;
        }
    }
}

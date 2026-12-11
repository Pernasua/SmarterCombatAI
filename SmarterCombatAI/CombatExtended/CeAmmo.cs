using System;
using System.Collections;
using System.Collections.Generic;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.CombatExtended
{
    internal static class CeAmmo
    {
        private static readonly Type AmmoUser = CeAccess.TypeNamed("CompAmmoUser");
        private static readonly Type Tactical = CeAccess.TypeNamed("IJobDriver_Tactical");
        private static readonly System.Reflection.MethodInfo StartReload = CeAccess.Method(AmmoUser, "TryStartReload");

        internal static ThingComp User(Pawn pawn) => CeAccess.Comp(pawn.equipment?.Primary, AmmoUser);
        internal static int MagazineSize(ThingComp user) => CeAccess.Read<int>(user, "MagSize");
        internal static int MagazineCount(ThingComp user) => CeAccess.Read<int>(user, "CurMagCount");
        internal static int Reserve(ThingComp user) => CeAccess.Read<object>(user, "CurAmmoSet") == null
            ? 0 : CeAccess.Read<int>(user, "MagsLeftReadOnly");
        internal static bool CanFire(Verb verb)
        {
            ThingComp user = CeAccess.Comp(verb.EquipmentSource, AmmoUser);
            return user == null || CeAccess.Read<bool>(user, "CanBeFiredNow", true);
        }

        internal static ThingDef SelectedAmmo(Pawn pawn) => CeAccess.Read<ThingDef>(User(pawn), "SelectedAmmo");

        internal static bool Reloading(Pawn pawn) => pawn.CurJobDef?.defName == "ReloadWeapon";

        private static IEnumerable Links(ThingComp user) =>
            CeAccess.Read<IEnumerable>(CeAccess.Read<object>(user, "CurAmmoSet"), "ammoTypes") ?? Array.Empty<object>();

        internal static void Append(Pawn pawn, List<BrainUsable> output)
        {
            ThingComp user = User(pawn);
            if (user == null) return;
            if (MagazineSize(user) > 0) output.Add(BrainUsable.OfOrder(UsableKind.Reload));
            if (!CeAccess.Read<bool>(user, "UseAmmo")) return;
            ThingDef selected = CeAccess.Read<ThingDef>(user, "SelectedAmmo");
            foreach (object link in Links(user))
            {
                ThingDef ammo = CeAccess.Read<ThingDef>(link, "ammo");
                if (ammo != null && ammo != selected && Count(pawn, ammo) > 0)
                {
                    output.Add(new BrainUsable { Kind = UsableKind.SwitchAmmo, Ammo = ammo });
                }
            }
        }

        internal static bool Ready(Pawn pawn, BrainUsable usable)
        {
            ThingComp user = User(pawn);
            if (user == null || !pawn.Spawned || pawn.Downed || pawn.Dead || Reloading(pawn)
                || Tactical?.IsInstanceOfType(pawn.jobs.curDriver) == true
                || CeAccess.Read<Pawn>(user, "Wielder") != pawn)
            {
                return false;
            }

            if (usable.Kind == UsableKind.SwitchAmmo)
            {
                return CeAccess.Read<bool>(user, "UseAmmo") && usable.Ammo != null
                    && usable.Ammo != CeAccess.Read<ThingDef>(user, "SelectedAmmo")
                    && Count(pawn, usable.Ammo) > 0 && ProjectileFor(user, usable.Ammo) != null;
            }

            if (MagazineSize(user) <= 0 || CeAccess.Read<int>(user, "_lastReloadJobTick", -1) == Find.TickManager.TicksGame)
                return false;
            if (!CeAccess.Read<bool>(user, "UseAmmo")) return true;
            bool oneAtATime = CeAccess.Read<bool>(CeAccess.Read<object>(user, "Props"), "reloadOneAtATime")
                && CeAccess.Read<ThingDef>(user, "SelectedAmmo") == CeAccess.Read<ThingDef>(user, "CurrentAmmo");
            return (!oneAtATime || !CeAccess.Read<bool>(user, "FullMagazine"))
                && (CeAccess.Read<bool>(user, "HasAmmo") || !oneAtATime && MagazineCount(user) > 0);
        }

        internal static string Order(Pawn pawn, BrainUsable usable)
        {
            if (!Ready(pawn, usable)) return "the weapon cannot reload or switch ammunition now";
            ThingComp user = User(pawn);
            if (usable.Kind == UsableKind.SwitchAmmo && !CeAccess.Set(user, "SelectedAmmo", usable.Ammo))
            {
                return "Combat Extended refused the ammunition selection";
            }

            if (MagazineSize(user) == 0) return null;
            StartReload?.Invoke(user, null);
            return Reloading(pawn) ? null : "Combat Extended did not start reloading";
        }

        internal static AbilityRowValues Row(Pawn pawn, BrainUsable usable)
        {
            ThingComp user = User(pawn);
            bool reload = usable.Kind == UsableKind.Reload;
            ThingDef projectile = reload ? CeAccess.Read<ThingDef>(user, "SelectedAmmoProjectile") : ProjectileFor(user, usable.Ammo);
            Thing gun = user?.parent;
            var penetration = CeRead.RoundPenetration(projectile, gun);
            int ticks = 0;
            if (MagazineSize(user) > 0)
            {
                object props = CeAccess.Read<object>(user, "Props");
                float seconds = CeAccess.Read<float>(props, "reloadTime");
                if (CeAccess.Read<bool>(pawn.equipment.PrimaryEq?.PrimaryVerb?.verbProps, "useEquipmentStatValues"))
                    seconds = CeAccess.Stat(gun, "ReloadTime", seconds);
                float factor = CeAccess.Stat(gun, "CE_RangedWeapon_ReloadFactor", 1f);
                float speed = CeAccess.Stat(pawn, "ReloadSpeed", 1f);
                if (speed > 0f) ticks = Mathf.CeilToInt(Mathf.RoundToInt(seconds * 60f) * factor / speed);
            }

            return new AbilityRowValues
            {
                Ready = Ready(pawn, usable),
                TargetMode = TargetMode.Self,
                WarmupTicks = ticks,
                IsReload = reload,
                IsAmmoSwitch = !reload,
                AltPenetrationSharp = penetration.Sharp,
                AltPenetrationBlunt = penetration.Blunt,
            };
        }

        private static ThingDef ProjectileFor(ThingComp user, ThingDef ammo)
        {
            foreach (object link in Links(user))
            {
                if (CeAccess.Read<ThingDef>(link, "ammo") == ammo)
                    return CeAccess.Read<ThingDef>(link, "projectile");
            }

            return null;
        }

        private static int Count(Pawn pawn, ThingDef ammo)
        {
            int count = 0;
            if (pawn.inventory?.innerContainer is ThingOwner inventory)
            {
                foreach (Thing item in inventory)
                {
                    if (item.def == ammo) count += item.stackCount;
                }
            }

            return count;
        }
    }
}

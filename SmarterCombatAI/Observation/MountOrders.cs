using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.CombatExtended;
using SmarterCombatAI.Control;
using Verse;
using Verse.AI;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Live RimWorld &amp; Combat Extended queries for mannable emplacements in schemas v4_mount (10)
    /// and v4_ce_mount (11) (rwsim env/usable.cpp, ai/mortar_jobs.cpp, combat/turret.cpp, env/decision.cpp).
    /// Supports both vanilla <see cref="Building_TurretGun"/> and CE's <c>Building_TurretGunCE</c>.
    /// </summary>
    internal static class MountOrders
    {
        private static readonly AccessTools.FieldRef<Building_TurretGun, int> VanillaWarmupLeft =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstWarmupTicksLeft");

        private static readonly AccessTools.FieldRef<Building_TurretGun, int> VanillaCooldownLeft =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstCooldownTicksLeft");

        private static readonly AccessTools.FieldRef<CompMannable, Pawn> MannableLastPawn =
            AccessTools.FieldRefAccess<CompMannable, Pawn>("lastManPawn");

        private static readonly AccessTools.FieldRef<CompMannable, int> MannableLastTick =
            AccessTools.FieldRefAccess<CompMannable, int>("lastManTick");

        private static bool ceResolved;
        private static Type ceAmmoUserType;
        private static MethodInfo ceCanReload;
        private static MethodInfo ceWithinFireArc;

        private static void EnsureCeResolved()
        {
            if (ceResolved)
            {
                return;
            }

            ceResolved = true;
            if (!CeDetector.Active)
            {
                return;
            }

            ceAmmoUserType = CeAccess.TypeNamed("CompAmmoUser");
            Type reloadUtils = CeAccess.TypeNamed("CombatExtended.Jobs.Utils.JobGiverUtils_Reload");
            ceCanReload = CeAccess.Method(reloadUtils, "CanReload", typeof(Pawn), typeof(Thing), typeof(bool), typeof(bool));
            Type fireArc = CeAccess.TypeNamed("CompFireArc");
            ceWithinFireArc = CeAccess.Method(fireArc, "WithinFireArc", typeof(LocalTargetInfo));
        }

        internal static bool IsTurretCrewJob(Job job, Thing turret)
        {
            return job?.def != null && turret != null && job.targetA.Thing == turret
                   && (job.def == JobDefOf.ManTurret || job.def.defName == "ReloadTurret");
        }

        /// <summary>The friendly mannable turret anchored at <paramref name="cell"/> (rwsim mannable_at).</summary>
        internal static Building_Turret MannableAt(Pawn pawn, IntVec3 cell)
        {
            Map map = pawn?.Map;
            if (map == null || !cell.InBounds(map))
            {
                return null;
            }

            Building_Turret turret = cell.GetEdifice(map) as Building_Turret ?? cell.GetFirstBuilding(map) as Building_Turret;
            return turret != null && turret.Spawned && turret.Position == cell
                   && turret.GetComp<CompMannable>() != null && turret.Faction == pawn.Faction
                ? turret
                : null;
        }

        /// <summary>The mannable turret the pawn's current ManTurret or ReloadTurret job addresses (rwsim crewed_turret).</summary>
        internal static Building_Turret CrewedTurret(Pawn pawn)
        {
            Job job = pawn?.CurJob;
            if (job?.def == null || (job.def != JobDefOf.ManTurret && job.def.defName != "ReloadTurret"))
            {
                return null;
            }

            return job.targetA.Thing is Building_Turret turret && turret.Spawned && turret.GetComp<CompMannable>() != null
                ? turret
                : null;
        }

        internal static Pawn ManningPawn(Building_Turret turret) => turret?.GetComp<CompMannable>()?.ManningPawn;

        internal static Pawn LastManPawn(Building_Turret turret)
        {
            CompMannable mannable = turret?.GetComp<CompMannable>();
            return mannable != null ? MannableLastPawn(mannable) : null;
        }

        /// <summary>The turret the pawn is actively manning at its seat right now (rwsim actively_manning).</summary>
        internal static Building_Turret ActivelyManning(Pawn pawn)
        {
            Building_Turret turret = CrewedTurret(pawn);
            return turret != null && pawn.CurJob?.def == JobDefOf.ManTurret && ManningPawn(turret) == pawn
                ? turret
                : null;
        }

        internal static void ClearManningPawn(Building_Turret turret, Pawn pawn)
        {
            CompMannable mannable = turret?.GetComp<CompMannable>();
            if (mannable != null && MannableLastPawn(mannable) == pawn)
            {
                MannableLastPawn(mannable) = null;
                MannableLastTick(mannable) = -1;
            }
        }

        internal static Thing TurretGun(Building_Turret turret)
        {
            if (turret is Building_TurretGun vanilla)
            {
                return vanilla.gun;
            }

            return CeDetector.Active ? CeAccess.Read<Thing>(turret, "Gun") : null;
        }

        internal static ThingComp CeAmmoComp(Building_Turret turret)
        {
            if (!CeDetector.Active || turret == null)
            {
                return null;
            }

            EnsureCeResolved();
            if (!(turret is Building_TurretGun))
            {
                ThingComp comp = CeAccess.Read<ThingComp>(turret, "CompAmmo");
                if (comp != null)
                {
                    return comp;
                }
            }

            return CeAccess.Comp(TurretGun(turret) as ThingWithComps, ceAmmoUserType);
        }

        internal static bool IsMortar(Building_Turret turret) => turret?.def?.building != null && turret.def.building.IsMortar;

        internal static bool TurretLoadsShells(Building_Turret turret)
        {
            Thing gun = TurretGun(turret);
            return gun != null && CeAmmoComp(turret) == null && gun.TryGetComp<CompChangeableProjectile>() != null;
        }

        internal static bool TurretProjectileOverhead(Building_Turret turret)
        {
            if (turret == null)
            {
                return false;
            }

            if (turret is Building_TurretGun vanilla)
            {
                return vanilla.AttackVerb?.ProjectileFliesOverhead() ?? false;
            }

            if (CeDetector.Active)
            {
                ThingDef proj = CeAccess.Read<ThingDef>(turret, "Projectile");
                if (proj?.projectile != null)
                {
                    return proj.projectile.flyOverhead;
                }
            }

            return turret.AttackVerb?.ProjectileFliesOverhead() ?? false;
        }

        internal static bool TurretActive(Building_Turret turret)
        {
            if (turret is Building_TurretGun vanilla)
            {
                return vanilla.Active;
            }

            return CeDetector.Active && CeAccess.Read<bool>(turret, "Active", true);
        }

        internal static bool TurretStunned(Building_Turret turret) =>
            turret?.GetComp<CompStunnable>()?.StunHandler?.Stunned ?? false;

        internal static int TurretWarmupTicksLeft(Building_Turret turret)
        {
            if (turret is Building_TurretGun vanilla)
            {
                return VanillaWarmupLeft(vanilla);
            }

            return CeDetector.Active ? CeAccess.Read<int>(turret, "burstWarmupTicksLeft") : 0;
        }

        internal static int TurretCooldownTicksLeft(Building_Turret turret)
        {
            if (turret is Building_TurretGun vanilla)
            {
                return VanillaCooldownLeft(vanilla);
            }

            return CeDetector.Active ? CeAccess.Read<int>(turret, "burstCooldownTicksLeft") : 0;
        }

        internal static float TurretEffectiveRange(Building_Turret turret)
        {
            Verb verb = turret?.AttackVerb;
            if (verb == null)
            {
                return 0f;
            }

            return turret is Building_TurretGun ? verb.EffectiveRange : verb.verbProps.range;
        }

        internal static float TurretEffectiveMinRange(Building_Turret turret)
        {
            Verb verb = turret?.AttackVerb;
            if (verb == null)
            {
                return 0f;
            }

            return turret is Building_TurretGun
                ? verb.verbProps.EffectiveMinRange(allowAdjacentShot: true)
                : verb.verbProps.minRange;
        }

        internal static float TurretAmmoFraction(Building_Turret turret)
        {
            ThingComp ceAmmo = CeAmmoComp(turret);
            if (ceAmmo != null)
            {
                int capacity = CeAccess.Read<int>(ceAmmo, "MagSize");
                if (capacity > 0)
                {
                    return (float)CeAccess.Read<int>(ceAmmo, "CurMagCount") / capacity;
                }

                return 1f;
            }

            if (TurretLoadsShells(turret))
            {
                CompChangeableProjectile shell = TurretGun(turret)?.TryGetComp<CompChangeableProjectile>();
                return shell != null && shell.Loaded ? 1f : 0f;
            }

            return 1f;
        }

        /// <summary>Whether the crew pawn is currently running ReloadTurret or fetching a vanilla mortar shell (rwsim turret_crew_reloading).</summary>
        internal static bool TurretCrewReloading(Pawn pawn, Building_Turret turret)
        {
            if (CrewedTurret(pawn) != turret)
            {
                return false;
            }

            Job job = pawn.CurJob;
            if (job.def.defName == "ReloadTurret")
            {
                return true;
            }

            return TurretLoadsShells(turret) && job.targetB.HasThing && !job.targetB.Thing.Destroyed
                   && ManningPawn(turret) != pawn;
        }

        /// <summary>Whether the pawn can crew the emplacement (rwsim can_crew_turret + CompMannable checks).</summary>
        internal static bool CanCrewTurret(Pawn pawn, Building_Turret turret)
        {
            if (pawn == null || turret == null || !pawn.Spawned || pawn.Dead || pawn.Downed
                || !pawn.RaceProps.ToolUser || !turret.Spawned || turret.Map != pawn.Map
                || !turret.def.hasInteractionCell || turret.Faction == null || turret.Faction != pawn.Faction
                || turret.IsForbidden(pawn) || turret.IsBurning()
                || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return false;
            }

            CompMannable mannable = turret.GetComp<CompMannable>();
            if (mannable == null)
            {
                return false;
            }

            if (mannable.Props.manWorkType != WorkTags.None && pawn.WorkTagIsDisabled(mannable.Props.manWorkType))
            {
                return false;
            }

            if (!mannable.Props.planetLayerWhitelist.NullOrEmpty()
                && !mannable.Props.planetLayerWhitelist.Contains(pawn.Map.Tile.LayerDef))
            {
                return false;
            }

            Pawn crew = mannable.ManningPawn;
            if (crew != null && crew != pawn)
            {
                return false;
            }

            IReadOnlyList<Pawn> pawns = pawn.Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn other = pawns[i];
                if (other == pawn || other.Downed || other.Dead)
                {
                    continue;
                }

                if (IsTurretCrewJob(other.CurJob, turret))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether the pawn can reserve and reach the turret's interaction cell to man it (rwsim can_man_turret).</summary>
        internal static bool CanManTurret(Pawn pawn, Building_Turret turret)
        {
            return CanCrewTurret(pawn, turret)
                   && pawn.CanReserveAndReach(turret, PathEndMode.InteractionCell, Danger.Deadly);
        }

        /// <summary>Whether the turret is ready to fire or its crew can supply/reload it (rwsim turret_has_supply).</summary>
        internal static bool TurretHasSupply(Pawn pawn, Building_Turret turret)
        {
            ThingComp ceAmmo = CeAmmoComp(turret);
            if (ceAmmo != null)
            {
                if (CeAccess.Read<bool>(ceAmmo, "CanBeFiredNow", false))
                {
                    return true;
                }

                if (CeAccess.Read<bool>(turret, "isReloading", false))
                {
                    return true;
                }

                EnsureCeResolved();
                if (ceCanReload != null)
                {
                    return (bool)ceCanReload.Invoke(null, new object[] { pawn, turret, false, false });
                }

                return false;
            }

            if (!(turret is Building_TurretGun vanilla))
            {
                return true;
            }

            // A stack being carried is already committed to the active crew's job.
            if (pawn.carryTracker?.CarriedThing != null && pawn.CurJob?.def == JobDefOf.ManTurret
                && pawn.CurJob.targetA.Thing == turret)
            {
                return true;
            }

            CompRefuelable refuel = vanilla.refuelableComp ?? vanilla.TryGetComp<CompRefuelable>();
            bool needsBarrel = refuel != null && !refuel.HasFuel && refuel.Props.fuelIsMortarBarrel
                               && !Find.Storyteller.difficulty.classicMortars;
            if (needsBarrel && JobDriver_ManTurret.FindFuelForTurret(pawn, vanilla) == null)
            {
                return false;
            }

            CompChangeableProjectile shell = vanilla.gun?.TryGetComp<CompChangeableProjectile>();
            bool needsShell = shell != null && !shell.Loaded;
            if (needsShell && JobDriver_ManTurret.FindAmmoForTurret(pawn, vanilla) == null)
            {
                return false;
            }

            return true;
        }

        /// <summary>Resolves a cell target to a hostile building standing there when present (rwsim turret_order_target).</summary>
        internal static LocalTargetInfo TurretOrderTarget(Pawn pawn, LocalTargetInfo target)
        {
            Map map = pawn?.Map;
            if (target.HasThing || map == null || !target.IsValid || !target.Cell.InBounds(map))
            {
                return target;
            }

            Building edifice = target.Cell.GetEdifice(map);
            if (edifice != null && pawn.HostileTo(edifice))
            {
                return edifice;
            }

            List<Thing> things = target.Cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building building && pawn.HostileTo(building))
                {
                    return building;
                }
            }

            return target;
        }

        /// <summary>Live range, roof, CE fire-arc and shoot-line check (rwsim combat::turret_can_target).</summary>
        internal static bool TurretCanTarget(Building_Turret turret, LocalTargetInfo target)
        {
            if (turret == null || !turret.Spawned || turret.GetComp<CompMannable>() == null || !target.IsValid)
            {
                return false;
            }

            Map map = turret.Map;
            if (map == null || !target.Cell.InBounds(map))
            {
                return false;
            }

            if (target.HasThing && (!target.Thing.Spawned || target.Thing.Map != map))
            {
                return false;
            }

            Verb verb = turret.AttackVerb;
            if (verb == null)
            {
                return false;
            }

            if (CeDetector.Active && !(turret is Building_TurretGun))
            {
                EnsureCeResolved();
                ThingComp fireArc = CeAccess.Read<ThingComp>(turret, "CompFireArc");
                if (fireArc != null && ceWithinFireArc != null && !(bool)ceWithinFireArc.Invoke(fireArc, new object[] { target }))
                {
                    return false;
                }
            }

            if (TurretProjectileOverhead(turret) || IsMortar(turret))
            {
                if (map.roofGrid.Roofed(turret.Position))
                {
                    return false;
                }

                RoofDef roof = map.roofGrid.RoofAt(target.Cell);
                if (roof != null && roof.isThickRoof)
                {
                    return false;
                }
            }

            float dist = (target.Cell - turret.Position).LengthHorizontal;
            float minRange = turret is Building_TurretGun
                ? verb.verbProps.EffectiveMinRange(target, turret)
                : verb.verbProps.minRange;
            float maxRange = turret is Building_TurretGun ? verb.EffectiveRange : verb.verbProps.range;
            if (dist < minRange || dist > maxRange)
            {
                return false;
            }

            return verb.TryFindShootLineFromTo(turret.Position, target, out _);
        }

        /// <summary>Whether an active enemy is adjacent to the crew's seat or inside the turret's minimum range (rwsim turret_crew_threatened).</summary>
        internal static bool TurretCrewThreatened(Pawn crew, Building_Turret turret)
        {
            if (crew == null || turret?.Map == null)
            {
                return false;
            }

            IntVec3 seat = turret.InteractionCell;
            float minRange = TurretEffectiveMinRange(turret);
            float minSq = minRange * minRange;
            IReadOnlyList<Pawn> pawns = turret.Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn enemy = pawns[i];
                if (enemy == crew || enemy.Downed || enemy.Dead)
                {
                    continue;
                }

                bool close = enemy.Position.AdjacentTo8WayOrInside(seat)
                             || enemy.Position.DistanceToSquared(turret.Position) < minSq;
                if (close && crew.HostileTo(enemy))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool Ready(Pawn pawn, UsableKind kind)
        {
            Job current = pawn.jobs?.curJob;
            if (current != null && current.def == null)
            {
                return false;
            }

            return kind == UsableKind.ManTurret ? pawn.RaceProps.ToolUser : ActivelyManning(pawn) != null;
        }

        internal static AbilityRowValues Row(Pawn pawn, UsableKind kind)
        {
            bool isMan = kind == UsableKind.ManTurret;
            bool isTarget = kind == UsableKind.TargetTurret;
            var row = new AbilityRowValues
            {
                Ready = Ready(pawn, kind),
                TargetMode = TargetMode.Cell,
                IsManTurret = isMan,
                IsTargetTurret = isTarget,
            };
            if (isTarget)
            {
                Building_Turret turret = ActivelyManning(pawn);
                if (turret != null)
                {
                    row.Range = TurretEffectiveRange(turret);
                    row.NeedsLineOfSight = !TurretProjectileOverhead(turret);
                    row.Effects = EffectFamilies.Bit(EffectFamily.Damage);
                    if (!row.NeedsLineOfSight)
                    {
                        row.EffectRadius = 3f;
                    }
                }
            }

            return row;
        }

        internal static bool ManTurretLegal(Pawn pawn, LocalTargetInfo target)
        {
            if (target.HasThing || !target.IsValid)
            {
                return false;
            }

            Building_Turret turret = MannableAt(pawn, target.Cell);
            return turret != null && CanManTurret(pawn, turret) && TurretHasSupply(pawn, turret);
        }

        internal static bool TargetTurretLegal(Pawn pawn, LocalTargetInfo target)
        {
            Building_Turret turret = ActivelyManning(pawn);
            if (turret == null || !CanCrewTurret(pawn, turret))
            {
                return false;
            }

            LocalTargetInfo order = TurretOrderTarget(pawn, target);
            if (order.HasThing)
            {
                if (!pawn.HostileTo(order.Thing))
                {
                    return false;
                }

                if (order.Thing is Pawn victim && (victim.Downed || victim.Dead))
                {
                    return false;
                }
            }
            else if (!TurretProjectileOverhead(turret))
            {
                return false;
            }

            return TurretCanTarget(turret, order);
        }

        internal static SelfMountValues SelfState(Pawn pawn)
        {
            var v = new SelfMountValues();
            Building_Turret turret = CrewedTurret(pawn);
            if (turret == null)
            {
                return v;
            }

            v.ManningTurret = ManningPawn(turret) == pawn && pawn.CurJob?.def == JobDefOf.ManTurret;
            v.TurretIsMortar = IsMortar(turret);
            v.TurretReloading = TurretCrewReloading(pawn, turret);
            v.TurretAmmo = TurretAmmoFraction(turret);
            v.TurretReady = v.ManningTurret && !v.TurretReloading && v.TurretAmmo > 0f
                            && TurretActive(turret) && !TurretStunned(turret)
                            && (!TurretProjectileOverhead(turret) || !turret.Map.roofGrid.Roofed(turret.Position))
                            && TurretWarmupTicksLeft(turret) == 0 && TurretCooldownTicksLeft(turret) == 0;
            v.TurretMinRange = TurretEffectiveMinRange(turret);
            v.TurretMaxRange = TurretEffectiveRange(turret);
            v.TurretForcedTarget = turret.ForcedTarget.IsValid;
            v.TurretSupply = v.TurretReloading || TurretHasSupply(pawn, turret);
            return v;
        }
    }
}

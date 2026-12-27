using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Settings;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SmarterCombatAI.Control
{
    /// <summary>The setting that controls a pawn. Combat mechs share one setting across factions.</summary>
    public enum Seat : byte
    {
        None,
        Raider,
        Ally,
        Colonist,
        Mechanoid,
    }

    /// <summary>The control table's answer for a pawn now: whether the brain may drive it, and where it may go.</summary>
    public struct DutyControl
    {
        public bool Controlled;
        internal Area PlayerArea;
        public bool HasArea;
        public IntVec3 AreaCenter;
        public float AreaRadius;
        public LocalEngagementMode EngagementMode;
        public float LocalEngageRadius;
        public bool DisallowManTurret;

        public bool AllowManTurret => !DisallowManTurret;

        public bool AreaContains(IntVec3 cell) =>
            (!HasArea || cell.InHorDistOf(AreaCenter, AreaRadius)) && (PlayerArea == null || PlayerArea[cell]);
    }

    /// <summary>
    /// RimWorld's Lord sets the squad's goal. Its toil can reserve the pawn for work such as
    /// leaving, rescuing the wounded or stealing. The current duty then determines whether
    /// the brain can fight freely, must defend its assigned area or should leave the job alone.
    /// Camp defenders and escorts keep their duties until fighting reaches their group.
    /// </summary>
    public static class ControlTable
    {
        private static bool FightsAnywhere(DutyDef duty) =>
            duty == DutyDefOf.AssaultColony
            || duty == DutyDefOf.HuntEnemiesIndividual
            || duty == DutyDefOf.HuntDownColonists;

        private static bool DefendsArea(DutyDef duty) =>
            duty == DutyDefOf.Defend
            || duty == DutyDefOf.DefendBase
            || duty == DutyDefOf.Escort
            || duty == DutyDefOf.DefendInvoker;

        /// <summary>Duties that keep their combat-drug step when the brain takes over.</summary>
        public static IEnumerable<DutyDef> DrivenDuties
        {
            get
            {
                foreach (DutyDef duty in DefDatabase<DutyDef>.AllDefsListForReading)
                {
                    if (FightsAnywhere(duty) || DefendsArea(duty) || duty == DutyDefOf.ManClosestTurret)
                        yield return duty;
                }
            }
        }

        public static Seat SeatOf(Pawn pawn)
        {
            Faction faction = pawn.Faction;
            if (faction == null || pawn.IsPrisoner)
            {
                return Seat.None;
            }

            if (pawn.RaceProps.IsMechanoid)
            {
                return Seat.Mechanoid;
            }

            if (faction.IsPlayer)
            {
                return Seat.Colonist;
            }

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null)
            {
                return Seat.None;
            }

            return faction.HostileTo(player) ? Seat.Raider : Seat.Ally;
        }

        /// <summary>Whether the settings give the brain this seat (a colonist also needs its own opt-in).</summary>
        public static bool SeatEnabled(Seat seat, BrainSettings settings)
        {
            switch (seat)
            {
                case Seat.Raider: return settings.SeatRaiders;
                case Seat.Ally: return settings.SeatAllies;
                case Seat.Colonist: return settings.SeatColonists;
                case Seat.Mechanoid: return settings.SeatMechanoids;
                default: return false;
            }
        }

        internal static MechWorkModeDef BlockingMechMode(Pawn pawn)
        {
            if (pawn.Faction?.IsPlayer != true || !pawn.RaceProps.IsMechanoid)
                return null;

            MechWorkModeDef mode = pawn.GetMechWorkMode();
            return RaidControlRules.AllowMechWorkMode(mode?.defName) ? null : mode;
        }

        /// <summary>Whether the pawn's current state, Lord toil and duty allow combat control.</summary>
        public static DutyControl ForPawn(Pawn pawn)
        {
            if (pawn.InMentalState || BlockingMechMode(pawn) != null)
                return default;

            var control = new DutyControl();
            bool isPlayer = pawn.Faction?.IsPlayer == true;
            Lord lord = pawn.GetLord();
            if (lord == null)
            {
                if (!isPlayer)
                    return control;

                // Let RimWorld bring an out-of-area pawn back before issuing combat orders.
                Area area = pawn.Spawned ? pawn.playerSettings?.EffectiveAreaRestrictionInPawnCurrentMap : null;
                if (area != null && area.TrueCount > 0)
                    control.PlayerArea = area;

                control.Controlled = control.AreaContains(pawn.Position);
                return control;
            }

            if (GameKeepsToil(lord.CurLordToil))
            {
                return control;
            }

            PawnDuty duty = pawn.mindState?.duty;
            if (duty?.def == null)
            {
                return control;
            }

            bool isSiegeToil = lord.CurLordToil is LordToil_Siege;
            control.DisallowManTurret = !RaidControlRules.AllowManTurretInToil(isSiegeToil);

            bool supportsManning = (ModelHost.Model?.Schema?.Version ?? 0) >= 10;
            if (FightsAnywhere(duty.def) || (supportsManning && duty.def == DutyDefOf.ManClosestTurret))
            {
                control.Controlled = true;
                return control;
            }

            bool siegeBuilder = isSiegeToil && !isPlayer && duty.def == DutyDefOf.Build;
            if (!siegeBuilder && !DefendsArea(duty.def))
                return control;

            control.Controlled = true;
            if (duty.focus.IsValid && duty.radius >= 0f)
            {
                control.HasArea = true;
                control.AreaCenter = duty.focus.Cell;
                control.AreaRadius = duty.radius;
            }

            if (siegeBuilder)
            {
                control.EngagementMode = LocalEngagementMode.CloseDefenseOnly;
                control.LocalEngageRadius = RaidControlRules.SiegeBuilderCloseRadiusCells;
            }
            else if (!isPlayer)
            {
                control.EngagementMode = LocalEngagementMode.SquadLocal;
                control.LocalEngageRadius = RaidControlRules.SquadEngageRadius(control.HasArea ? control.AreaRadius : 0f);
            }

            return control;
        }

        /// <summary>Leave exits, rescues, theft and other non-combat orders to the lord.</summary>
        public static bool GameKeepsToil(LordToil toil) =>
            toil is null or LordToil_PanicFlee
                or LordToil_ExitMap or LordToil_ExitMapAndDefendSelf or LordToil_ExitMapAndEscortCarriers
                or LordToil_ExitMapNear or LordToil_ExitMapRandom or LordToil_ExitMapTraderFighting
                or LordToil_EnterShuttleOrLeave or LordToil_PrepareCaravan_Leave
                or LordToil_KidnapCover or LordToil_StealCover or LordToil_TakeWoundedGuest;
    }
}

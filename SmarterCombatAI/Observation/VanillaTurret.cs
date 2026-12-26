using HarmonyLib;
using RimWorld;

namespace SmarterCombatAI.Observation
{
    /// <summary>Vanilla turret state shared by observations, orders and replay recording.</summary>
    internal static class VanillaTurret
    {
        private static readonly AccessTools.FieldRef<Building_TurretGun, int> WarmupTicks =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstWarmupTicksLeft");
        private static readonly AccessTools.FieldRef<Building_TurretGun, int> CooldownTicks =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstCooldownTicksLeft");

        internal static int WarmupLeft(Building_TurretGun turret) => WarmupTicks(turret);
        internal static int CooldownLeft(Building_TurretGun turret) => CooldownTicks(turret);
    }
}

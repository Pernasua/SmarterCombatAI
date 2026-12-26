using System.Runtime.CompilerServices;
using RimWorld;

namespace SmarterCombatAI.Observation
{
    /// <summary>Vanilla turret state shared by observations, orders and replay recording.</summary>
    internal static class VanillaTurret
    {
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "burstWarmupTicksLeft")]
        internal static extern ref readonly int WarmupLeft(Building_TurretGun turret);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "burstCooldownTicksLeft")]
        internal static extern ref readonly int CooldownLeft(Building_TurretGun turret);
    }
}

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// How a usable picks its target (rwsim env/usable.hpp TargetMode), in the label order of the
    /// ability row's target_mode field.
    /// </summary>
    public enum TargetMode : byte
    {
        /// <summary>No target: it acts on its user (AbilityDef.targetRequired false, a self pop, a drug).</summary>
        Self,

        /// <summary>A pawn target, every effect harmful (damage, stun, debuff, berserk).</summary>
        PawnEnemy,

        /// <summary>A pawn target, every effect helpful (buff, invisibility, shield bubble, heal_or_tend).</summary>
        PawnAlly,

        /// <summary>A pawn target with mixed or neutral effects (a teleport).</summary>
        PawnAny,

        /// <summary>The ground (targetParams.canTargetLocations): an area effect or a placement.</summary>
        Cell,

        /// <summary>A thing and a destination cell (a WithDest comp with destination Selected: Skip; a carry).</summary>
        DualPawnToCell,
    }

    /// <summary>
    /// The effect families of usables (rwsim env/usable.hpp EffectFamily): one bit each in an
    /// ability row's effects (the first twelve, schema v2's field) and effects_v4 (the last three).
    /// </summary>
    public enum EffectFamily : byte
    {
        Damage,
        Stun,
        Debuff,
        Buff,
        TeleportOrJump,
        Wallraise,
        Smoke,
        ShieldBubble,
        Invisibility,
        Berserk,
        SpawnTurret,
        Firefoam,
        HealOrTend,
        ExtinguishFire,
        CarryDowned,
    }

    /// <summary>The effect families' bits and the schema labels of the target modes and effect families.</summary>
    public static class EffectFamilies
    {
        public const int Count = 15;

        /// <summary>The families schema v2's effects field shows; v4's effects_v4 shows the rest.</summary>
        public const int V2Count = 12;

        /// <summary>Every family of schemas v2 and v3_ce.</summary>
        public const ushort V2Mask = (1 << V2Count) - 1;

        /// <summary>The harmful families: a pawn target whose effects are all of them is pawn_enemy.</summary>
        public static readonly ushort Harmful =
            (ushort)(Bit(EffectFamily.Damage) | Bit(EffectFamily.Stun) | Bit(EffectFamily.Debuff) | Bit(EffectFamily.Berserk));

        /// <summary>The helpful families: a pawn target whose effects are all of them is pawn_ally.</summary>
        public static readonly ushort Helpful = (ushort)(Bit(EffectFamily.Buff) | Bit(EffectFamily.Invisibility)
            | Bit(EffectFamily.ShieldBubble) | Bit(EffectFamily.HealOrTend));

        public static readonly string[] TargetModeLabels = { "self", "pawn_enemy", "pawn_ally", "pawn_any", "cell", "dual_pawn_to_cell" };

        /// <summary>The labels of schema v2's effects field.</summary>
        public static readonly string[] V2Labels =
        {
            "damage", "stun", "debuff", "buff", "teleport_or_jump", "wallraise", "smoke", "shield_bubble", "invisibility", "berserk",
            "spawn_turret", "firefoam",
        };

        /// <summary>The labels of schema v4's effects_v4 field.</summary>
        public static readonly string[] V4Labels = { "heal_or_tend", "extinguish_fire", "carry_downed" };

        public static ushort Bit(EffectFamily family) => (ushort)(1u << (int)family);
    }

    /// <summary>
    /// What schema v4's weapon fields show of a weapon by its own def and stats, before any
    /// wielder's (rwsim env/usable.hpp WeaponDescription): ranged or not, its primary verb's
    /// range, its damage per second and its armor penetration. Absent: every field 0.
    /// </summary>
    public struct WeaponValues
    {
        public bool Present;
        public bool Ranged;
        public float Range;
        public float Dps;
        public float ArmorPenetration;
    }

    /// <summary>
    /// A usable's row as the ability family shows it (rwsim env/usable.hpp UsableMechanics and
    /// observation.cpp write_ability), the raw values before the schema's transforms.
    /// </summary>
    public struct AbilityRowValues
    {
        public bool IsReload;
        public bool IsAmmoSwitch;
        public float AltPenetrationSharp;
        public float AltPenetrationBlunt;
        /// <summary>Every check of the use path that does not read a target passes.</summary>
        public bool Ready;

        /// <summary>Some target (and destination) is legal now: the row's flag in the action mask.</summary>
        public bool HasLegalUse;

        public int CooldownTicksLeft;
        public bool UsesCharges;
        public int Charges;
        public int MaxCharges;
        public int WarmupTicks;
        public float Range;
        public float EffectRadius;
        public bool NeedsLineOfSight;
        public float PsyfocusCost;
        public float EntropyGain;
        public int EffectDurationTicks;
        public bool IsDrug;
        public TargetMode TargetMode;

        /// <summary>Every effect family (<see cref="EffectFamilies.Bit"/>); v2 shows the first twelve.</summary>
        public ushort Effects;

        public float HemogenCost;
        public bool IsWeaponSwitch;
        public bool IsWeaponPickup;
        public bool IsPickupToInventory;
        public bool IsManTurret;
        public bool IsTargetTurret;
        public bool IsWearApparel;
        public bool IsUseOutfitStand;

        /// <summary>The carried weapon a switch draws; absent on any other row.</summary>
        public WeaponValues Weapon;

        /// <summary>charges_left: charges over the maximum, 1 for a usable without charges, 0 for a maximum of 0.</summary>
        public float ChargesLeft
        {
            get
            {
                if (!UsesCharges)
                {
                    return 1f;
                }

                return MaxCharges > 0 ? (float)Charges / MaxCharges : 0f;
            }
        }
    }
}

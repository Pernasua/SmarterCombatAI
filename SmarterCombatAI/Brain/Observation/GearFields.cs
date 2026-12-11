namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// What a Wear order on the apparel lying at an ability cell, or a swap at the outfit stand
    /// there, would change for the deciding pawn (rwsim env/usable.hpp GearDescription), as schemas
    /// v4_gear (12) and v4_ce_gear (13) show it: the armor deltas on the self family's armor scale.
    /// Absent (neither apparel nor a stocked stand): every field 0.
    /// </summary>
    public struct GearValues
    {
        /// <summary>The self family's scale of Vanilla's overall armor (its armor_sharp, armor_blunt and armor_heat).</summary>
        public const float VanillaArmorScale = 0.5f;

        /// <summary>The scale of Combat Extended's sharp armor in mm RHA (rwsim kRhaScale).</summary>
        public const float RhaScale = 0.05f;

        /// <summary>The scale of Combat Extended's blunt armor in MPa (rwsim kMpaScale).</summary>
        public const float MpaScale = 0.01f;

        public bool Apparel;
        public bool OutfitStand;

        /// <summary>The overall armor after the order less the armor now, scaled (<see cref="SetArmorDeltas"/>).</summary>
        public float SharpDelta;

        public float BluntDelta;
        public float HeatDelta;
        public bool GivesShieldBelt;
        public bool GivesUtilityPack;
        public bool GivesVacsuit;

        /// <summary>The job's wait: the apparel's EquipDelay and the delays of what it replaces, or the swap's total.</summary>
        public int EquipTicks;

        /// <summary>The stand weapon's damage per second less the primary's; 0 without a stand weapon the pawn would take.</summary>
        public float StandWeaponDpsDelta;

        public bool StandWeaponEmp;

        /// <summary>
        /// rwsim GearDescription.upgrade: some armor rises, or the order gives a shield belt, a utility
        /// pack, vacuum resistance or a stronger stand weapon. The gear generator ranks these first.
        /// </summary>
        public bool Upgrade => SharpDelta > 0f || BluntDelta > 0f || HeatDelta > 0f || GivesShieldBelt || GivesUtilityPack
                               || GivesVacsuit || StandWeaponDpsDelta > 0f;

        /// <summary>
        /// Sets the armor deltas from the overall armor's raw changes (rwsim observation.cpp): Vanilla's
        /// ratings halved; under Combat Extended mm RHA times 0.05, MPa times 0.01 and heat halved.
        /// </summary>
        public void SetArmorDeltas(float sharp, float blunt, float heat, bool combatExtended)
        {
            SharpDelta = sharp * (combatExtended ? RhaScale : VanillaArmorScale);
            BluntDelta = blunt * (combatExtended ? MpaScale : VanillaArmorScale);
            HeatDelta = heat * VanillaArmorScale;
        }
    }

    /// <summary>Schema v12/v13 suit-up state of the deciding pawn (rwsim observation.cpp SelfRow).</summary>
    public struct SelfGearValues
    {
        /// <summary>The pawn runs a Wear or UseOutfitStand job.</summary>
        public bool SuitingUp;

        /// <summary>The job's ticks left (rwsim gear_job_ticks_left): its whole wait before it starts, then the wait's rest.</summary>
        public int SuitUpTicksLeft;
    }

    /// <summary>
    /// The two self-family fields added in schemas v4_gear (12) and v4_ce_gear (13)
    /// (formats.md #gear-observation-schemas; rwsim observation.cpp write_self).
    /// </summary>
    public sealed class SelfGearFields
    {
        private readonly FieldSlot isSuitingUp;
        private readonly FieldSlot suitUpTicksLeft;

        public SelfGearFields(FamilyBinding f)
        {
            isSuitingUp = f.Flag("is_suiting_up");
            suitUpTicksLeft = f.Ticks("suit_up_ticks_left");
        }

        public void Write(RowWriter row, in SelfGearValues v)
        {
            row.Flag(isSuitingUp, v.SuitingUp);
            row.Ticks(suitUpTicksLeft, v.SuitUpTicksLeft);
        }
    }
}

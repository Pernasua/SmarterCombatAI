namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>Schema v10/v11 mannable-turret state of the deciding pawn (rwsim observation.cpp SelfRow).</summary>
    public struct SelfMountValues
    {
        public bool ManningTurret;
        public bool TurretIsMortar;
        public bool TurretReady;
        public bool TurretReloading;
        public float TurretAmmo;
        public float TurretMinRange;
        public float TurretMaxRange;
        public bool TurretForcedTarget;
        public bool TurretSupply;
    }

    /// <summary>
    /// The nine self-family fields added in schemas v4_mount (10) and v4_ce_mount (11)
    /// (formats.md #mannable-turret-observation-schemas; rwsim observation.cpp write_self).
    /// </summary>
    public sealed class SelfMountFields
    {
        private readonly FieldSlot isManningTurret;
        private readonly FieldSlot isMortar;
        private readonly FieldSlot ready;
        private readonly FieldSlot reloading;
        private readonly FieldSlot ammoFrac;
        private readonly FieldSlot minRangeNorm;
        private readonly FieldSlot maxRangeNorm;
        private readonly FieldSlot hasForcedTarget;
        private readonly FieldSlot supplyAvailable;

        public SelfMountFields(FamilyBinding f)
        {
            isManningTurret = f.Flag("is_manning_turret");
            isMortar = f.Flag("manning_turret_is_mortar");
            ready = f.Flag("manning_turret_ready");
            reloading = f.Flag("manning_turret_reloading");
            ammoFrac = f.Linear("manning_turret_ammo_frac");
            minRangeNorm = f.Linear("manning_turret_min_range_norm");
            maxRangeNorm = f.Linear("manning_turret_max_range_norm");
            hasForcedTarget = f.Flag("manning_turret_has_forced_target");
            supplyAvailable = f.Flag("manning_turret_supply_available");
        }

        public void Write(RowWriter row, in SelfMountValues v)
        {
            row.Flag(isManningTurret, v.ManningTurret);
            row.Flag(isMortar, v.TurretIsMortar);
            row.Flag(ready, v.TurretReady);
            row.Flag(reloading, v.TurretReloading);
            row.Linear(ammoFrac, v.TurretAmmo);
            row.Linear(minRangeNorm, v.TurretMinRange);
            row.Linear(maxRangeNorm, v.TurretMaxRange);
            row.Flag(hasForcedTarget, v.TurretForcedTarget);
            row.Flag(supplyAvailable, v.TurretSupply);
        }
    }
}

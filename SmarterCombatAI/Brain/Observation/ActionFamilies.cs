namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>One candidate row's raw values (rwsim env/candidates.hpp Candidate), before the schema's transforms.</summary>
    public struct CandidateValues
    {
        public float CrouchCoverHeight;
        public bool EmbrasureFire;
        public float SuppressionExposure;
        public bool SafeReload;
        public float Vacuum;
        /// <summary>The cell's offset from the deciding pawn.</summary>
        public int Dx;

        public int Dz;

        /// <summary>The travel flood's cost to the cell, 0 where it did not reach.</summary>
        public int TravelTicks;

        public ushort Generators;

        /// <summary>Mean over the threats of the cover their shots meet at the cell, 1 for a threat with no line to it; 0 without threats.</summary>
        public float Cover;

        /// <summary>Standing enemy rows whose cell sees the cell.</summary>
        public int EnemyLos;

        public float MyHitChance;
        public float TheirHitChance;

        /// <summary>To the nearest standing enemy row; -1 without one (has_enemy 0).</summary>
        public float NearestEnemyDistance;

        public bool RangeAdvantage;

        /// <summary>Degrees, 0 without a crossfire target.</summary>
        public float CrossfireAngle;

        public bool FriendlyFireFree;
        public bool InFriendlyTurretArc;
        public bool InHostileTurretArc;
        public bool AdjacentToFriendlyDoor;
        public bool AdjacentToHostileDoor;
        public bool AdjacentToBreach;

        /// <summary>To the nearest teammate, VIP and objective cell; -1 without one.</summary>
        public float NearestTeammateDistance;

        public float NearestVipDistance;
        public float ObjectiveDistance;
        public bool Reserved;

        /// <summary>The avoid grid's weight, 0 to 255.</summary>
        public int AvoidWeight;

        /// <summary>The values of a row with nothing measured yet: every distance -1 (none).</summary>
        public static CandidateValues Empty => new CandidateValues
        {
            NearestEnemyDistance = -1f,
            NearestTeammateDistance = -1f,
            NearestVipDistance = -1f,
            ObjectiveDistance = -1f,
        };
    }

    /// <summary>One ability cell row's raw values (rwsim env/ability_cells.hpp AbilityCell).</summary>
    public struct AbilityCellValues
    {
        public int Dx;
        public int Dz;

        /// <summary>Every generator's bit; v2's generators field shows the first ten, v4's generators_v4 the rest.</summary>
        public ushort Generators;

        /// <summary>The travel flood's cost to the cell; -1 where walking does not reach it (reachable 0).</summary>
        public int TravelTicks;

        public bool Standable;
        public bool Occupied;
        public float Cover;
        public int EnemyLos;
        public int EnemiesNear;
        public int AlliesNear;

        /// <summary>To the nearest standing enemy row and the nearest teammate; -1 without one.</summary>
        public float NearestEnemyDistance;

        public float NearestTeammateDistance;
        public bool InSmoke;
        public bool InFriendlyTurretArc;
        public bool InHostileTurretArc;

        /// <summary>The weapon lying on the cell (schema v4); absent without one.</summary>
        public WeaponValues Weapon;

        public bool FriendlyMannable;
        public bool MannableIsMortar;
        public bool MannableIsMannedByOther;
        public bool MannableHasSupply;
        public bool MannableInRangeOfEnemy;

        /// <summary>The apparel lying on the cell or the stocked outfit stand there (schema v12); absent without either.</summary>
        public GearValues Gear;

        public static AbilityCellValues Empty => new AbilityCellValues
        {
            TravelTicks = -1,
            NearestEnemyDistance = -1f,
            NearestTeammateDistance = -1f,
        };
    }

    /// <summary>
    /// The candidate family's fields (formats.md, rwsim-obs-schema-2 "candidate"; rwsim
    /// observation.cpp write_candidate), bound once per schema. Schema v3_ce's crouch, embrasure,
    /// suppression and reload fields are Combat Extended's and stay unbound, so a CE schema is
    /// refused when it loads.
    /// </summary>
    public sealed class CandidateFields
    {
        private readonly FieldSlot pos;
        private readonly FieldSlot travelTicks;
        private readonly FieldSlot generators;
        private readonly FieldSlot cover;
        private readonly FieldSlot enemyLos;
        private readonly FieldSlot myHitChance;
        private readonly FieldSlot theirHitChance;
        private readonly FieldSlot hasEnemy;
        private readonly FieldSlot nearestEnemyDistance;
        private readonly FieldSlot rangeAdvantage;
        private readonly FieldSlot crossfireAngle;
        private readonly FieldSlot friendlyFireFree;
        private readonly FieldSlot inFriendlyTurretArc;
        private readonly FieldSlot inHostileTurretArc;
        private readonly FieldSlot adjacentToFriendlyDoor;
        private readonly FieldSlot adjacentToHostileDoor;
        private readonly FieldSlot adjacentToBreach;
        private readonly FieldSlot hasTeammate;
        private readonly FieldSlot nearestTeammateDistance;
        private readonly FieldSlot hasVip;
        private readonly FieldSlot nearestVipDistance;
        private readonly FieldSlot hasObjective;
        private readonly FieldSlot objectiveDistance;
        private readonly FieldSlot reserved;
        private readonly FieldSlot avoidWeight;
        private readonly FieldSlot crouchCoverHeight;
        private readonly FieldSlot embrasureFire;
        private readonly FieldSlot suppressionExposure;
        private readonly FieldSlot safeReload;
        private readonly FieldSlot vacuum;

        public CandidateFields(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("candidate");
            pos = f.RelPos("pos");
            travelTicks = f.Ticks("travel_ticks");
            generators = f.MultiHot("generators", CandidateGenerators.Labels);
            cover = f.Linear("cover");
            enemyLos = f.Log1p("enemy_los");
            myHitChance = f.Linear("my_hit_chance");
            theirHitChance = f.Linear("their_hit_chance");
            hasEnemy = f.Flag("has_enemy");
            nearestEnemyDistance = f.Log1p("nearest_enemy_distance");
            rangeAdvantage = f.Flag("range_advantage");
            crossfireAngle = f.Linear("crossfire_angle");
            friendlyFireFree = f.Flag("friendly_fire_free");
            inFriendlyTurretArc = f.Flag("in_friendly_turret_arc");
            inHostileTurretArc = f.Flag("in_hostile_turret_arc");
            adjacentToFriendlyDoor = f.Flag("adjacent_to_friendly_door");
            adjacentToHostileDoor = f.Flag("adjacent_to_hostile_door");
            adjacentToBreach = f.Flag("adjacent_to_breach");
            hasTeammate = f.Flag("has_teammate");
            nearestTeammateDistance = f.Log1p("nearest_teammate_distance");
            hasVip = f.Flag("has_vip");
            nearestVipDistance = f.Log1p("nearest_vip_distance");
            hasObjective = f.Flag("has_objective");
            objectiveDistance = f.Log1p("objective_distance");
            reserved = f.Flag("reserved");
            avoidWeight = f.Linear("avoid_weight");
            crouchCoverHeight = f.Linear("crouch_cover_height");
            embrasureFire = f.Flag("embrasure_fire_flag");
            suppressionExposure = f.Linear("suppression_exposure");
            safeReload = f.Flag("safe_reload_cell_flag");
            vacuum = f.Linear("vacuum");
        }

        public void Write(RowWriter row, in CandidateValues v)
        {
            row.RelPos(pos, v.Dx, v.Dz);
            row.Ticks(travelTicks, v.TravelTicks);
            row.MultiHot(generators, v.Generators);
            row.Linear(cover, v.Cover);
            row.Log1p(enemyLos, v.EnemyLos);
            row.Linear(myHitChance, v.MyHitChance);
            row.Linear(theirHitChance, v.TheirHitChance);
            Distance(row, hasEnemy, nearestEnemyDistance, v.NearestEnemyDistance);
            row.Flag(rangeAdvantage, v.RangeAdvantage);
            row.Linear(crossfireAngle, v.CrossfireAngle);
            row.Flag(friendlyFireFree, v.FriendlyFireFree);
            row.Flag(inFriendlyTurretArc, v.InFriendlyTurretArc);
            row.Flag(inHostileTurretArc, v.InHostileTurretArc);
            row.Flag(adjacentToFriendlyDoor, v.AdjacentToFriendlyDoor);
            row.Flag(adjacentToHostileDoor, v.AdjacentToHostileDoor);
            row.Flag(adjacentToBreach, v.AdjacentToBreach);
            Distance(row, hasTeammate, nearestTeammateDistance, v.NearestTeammateDistance);
            Distance(row, hasVip, nearestVipDistance, v.NearestVipDistance);
            Distance(row, hasObjective, objectiveDistance, v.ObjectiveDistance);
            row.Flag(reserved, v.Reserved);
            row.Linear(avoidWeight, v.AvoidWeight);
            row.Linear(crouchCoverHeight, v.CrouchCoverHeight);
            row.Flag(embrasureFire, v.EmbrasureFire);
            row.Linear(suppressionExposure, v.SuppressionExposure);
            row.Flag(safeReload, v.SafeReload);
            row.Linear(vacuum, v.Vacuum);
        }

        /// <summary>A distance the sim writes as a has flag (d at least 0) and log1p(d), so -1 writes 0 and 0.</summary>
        internal static void Distance(RowWriter row, FieldSlot has, FieldSlot distance, float value)
        {
            row.Flag(has, value >= 0f);
            row.Log1p(distance, value);
        }
    }

    /// <summary>
    /// The ability family's fields (formats.md, rwsim-obs-schema-2 "ability", schema v4's
    /// healing and weapon fields, and the turret and gear kinds of v10 to v13; rwsim observation.cpp
    /// write_ability). v3_ce's reload, ammunition switch and penetration fields are Combat Extended's
    /// and stay unbound.
    /// </summary>
    public sealed class AbilityFields
    {
        private readonly FieldSlot availableNow;
        private readonly FieldSlot hasLegalUse;
        private readonly FieldSlot cooldownTicksLeft;
        private readonly FieldSlot usesCharges;
        private readonly FieldSlot chargesLeft;
        private readonly FieldSlot warmupTicks;
        private readonly FieldSlot range;
        private readonly FieldSlot effectRadius;
        private readonly FieldSlot needsLos;
        private readonly FieldSlot psyfocusCost;
        private readonly FieldSlot entropyGain;
        private readonly FieldSlot effectDuration;
        private readonly FieldSlot isDrug;
        private readonly FieldSlot targetMode;
        private readonly FieldSlot effects;
        private readonly FieldSlot effectsV4;
        private readonly FieldSlot hemogenCost;
        private readonly FieldSlot isWeaponSwitch;
        private readonly FieldSlot isWeaponPickup;
        private readonly FieldSlot isPickupToInventory;
        private readonly FieldSlot isReload;
        private readonly FieldSlot isAmmoSwitch;
        private readonly FieldSlot altPenetrationSharp;
        private readonly FieldSlot altPenetrationBlunt;
        private readonly WeaponFields weapon;
        private readonly FieldSlot isManTurret;
        private readonly FieldSlot isTargetTurret;
        private readonly FieldSlot isWearApparel;
        private readonly FieldSlot isUseOutfitStand;

        public AbilityFields(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("ability");
            availableNow = f.Flag("available_now");
            hasLegalUse = f.Flag("has_legal_use");
            cooldownTicksLeft = f.Ticks("cooldown_ticks_left");
            usesCharges = f.Flag("uses_charges");
            chargesLeft = f.Linear("charges_left");
            warmupTicks = f.Ticks("warmup_ticks");
            range = f.Linear("range");
            effectRadius = f.Linear("effect_radius");
            needsLos = f.Flag("needs_los");
            psyfocusCost = f.Linear("psyfocus_cost");
            entropyGain = f.Linear("entropy_gain");
            effectDuration = f.Ticks("effect_duration");
            isDrug = f.Flag("is_drug");
            targetMode = f.OneHot("target_mode", EffectFamilies.TargetModeLabels);
            effects = f.MultiHot("effects", EffectFamilies.V2Labels);
            effectsV4 = f.MultiHot("effects_v4", EffectFamilies.V4Labels);
            hemogenCost = f.Linear("hemogen_cost");
            isWeaponSwitch = f.Flag("is_weapon_switch");
            isWeaponPickup = f.Flag("is_weapon_pickup");
            isPickupToInventory = f.Flag("is_pickup_to_inventory");
            isReload = f.Flag("is_reload");
            isAmmoSwitch = f.Flag("is_ammo_switch");
            altPenetrationSharp = f.Linear("alt_penetration_rha");
            altPenetrationBlunt = f.Linear("alt_penetration_mpa");
            weapon = new WeaponFields(f);
            isManTurret = f.Flag("is_man_turret");
            isTargetTurret = f.Flag("is_target_turret");
            isWearApparel = f.Flag("is_wear_apparel");
            isUseOutfitStand = f.Flag("is_use_outfit_stand");
        }

        public void Write(RowWriter row, in AbilityRowValues v)
        {
            row.Flag(availableNow, v.Ready);
            row.Flag(hasLegalUse, v.HasLegalUse);
            row.Ticks(cooldownTicksLeft, v.CooldownTicksLeft);
            row.Flag(usesCharges, v.UsesCharges);
            row.Linear(chargesLeft, v.ChargesLeft);
            row.Ticks(warmupTicks, v.WarmupTicks);
            row.Linear(range, v.Range);
            row.Linear(effectRadius, v.EffectRadius);
            row.Flag(needsLos, v.NeedsLineOfSight);
            row.Linear(psyfocusCost, v.PsyfocusCost);
            row.Linear(entropyGain, v.EntropyGain);
            row.Ticks(effectDuration, v.EffectDurationTicks);
            row.Flag(isDrug, v.IsDrug);
            row.OneHot(targetMode, (int)v.TargetMode);
            row.MultiHot(effects, v.Effects);
            row.MultiHot(effectsV4, (uint)v.Effects >> EffectFamilies.V2Count);
            row.Linear(hemogenCost, v.HemogenCost);
            row.Flag(isWeaponSwitch, v.IsWeaponSwitch);
            row.Flag(isWeaponPickup, v.IsWeaponPickup);
            row.Flag(isPickupToInventory, v.IsPickupToInventory);
            row.Flag(isReload, v.IsReload);
            row.Flag(isAmmoSwitch, v.IsAmmoSwitch);
            row.Linear(altPenetrationSharp, v.AltPenetrationSharp);
            row.Linear(altPenetrationBlunt, v.AltPenetrationBlunt);
            weapon.Write(row, v.Weapon);
            row.Flag(isManTurret, v.IsManTurret);
            row.Flag(isTargetTurret, v.IsTargetTurret);
            row.Flag(isWearApparel, v.IsWearApparel);
            row.Flag(isUseOutfitStand, v.IsUseOutfitStand);
        }
    }

    /// <summary>
    /// The ability_cell family's fields (formats.md, rwsim-obs-schema-2 "ability_cell", schema
    /// v4's weapon fields, and the turret and gear cells of v10 to v13; rwsim observation.cpp
    /// write_ability_cell).
    /// </summary>
    public sealed class AbilityCellFields
    {
        private readonly FieldSlot pos;
        private readonly FieldSlot generators;
        private readonly FieldSlot reachable;
        private readonly FieldSlot travelTicks;
        private readonly FieldSlot standable;
        private readonly FieldSlot occupied;
        private readonly FieldSlot cover;
        private readonly FieldSlot enemyLos;
        private readonly FieldSlot enemiesNear;
        private readonly FieldSlot alliesNear;
        private readonly FieldSlot hasEnemy;
        private readonly FieldSlot nearestEnemyDistance;
        private readonly FieldSlot hasTeammate;
        private readonly FieldSlot nearestTeammateDistance;
        private readonly FieldSlot inSmoke;
        private readonly FieldSlot inFriendlyTurretArc;
        private readonly FieldSlot inHostileTurretArc;
        private readonly FieldSlot generatorsV4;
        private readonly FieldSlot hasWeapon;
        private readonly WeaponFields weapon;
        private readonly FieldSlot generatorMannable;
        private readonly FieldSlot cellHasFriendlyMannable;
        private readonly FieldSlot cellMannableIsMortar;
        private readonly FieldSlot cellMannableIsMannedByOther;
        private readonly FieldSlot cellMannableHasSupply;
        private readonly FieldSlot cellMannableInRangeOfEnemy;
        private readonly FieldSlot generatorGear;
        private readonly FieldSlot cellHasApparel;
        private readonly FieldSlot cellHasOutfitStand;
        private readonly FieldSlot gearSharpArmorDelta;
        private readonly FieldSlot gearBluntArmorDelta;
        private readonly FieldSlot gearHeatArmorDelta;
        private readonly FieldSlot gearGivesShieldBelt;
        private readonly FieldSlot gearGivesUtilityPack;
        private readonly FieldSlot gearGivesVacsuit;
        private readonly FieldSlot gearEquipDelayNorm;
        private readonly FieldSlot gearStandWeaponDpsDelta;
        private readonly FieldSlot gearStandWeaponEmp;

        public AbilityCellFields(SchemaBinding binding)
        {
            FamilyBinding f = binding.Claim("ability_cell");
            pos = f.RelPos("pos");
            generators = f.MultiHot("generators", AbilityCellGenerators.V2Labels);
            reachable = f.Flag("reachable");
            travelTicks = f.Ticks("travel_ticks");
            standable = f.Flag("standable");
            occupied = f.Flag("occupied");
            cover = f.Linear("cover");
            enemyLos = f.Log1p("enemy_los");
            enemiesNear = f.Linear("enemies_near");
            alliesNear = f.Linear("allies_near");
            hasEnemy = f.Flag("has_enemy");
            nearestEnemyDistance = f.Log1p("nearest_enemy_distance");
            hasTeammate = f.Flag("has_teammate");
            nearestTeammateDistance = f.Log1p("nearest_teammate_distance");
            inSmoke = f.Flag("in_smoke");
            inFriendlyTurretArc = f.Flag("in_friendly_turret_arc");
            inHostileTurretArc = f.Flag("in_hostile_turret_arc");
            generatorsV4 = f.MultiHot("generators_v4", AbilityCellGenerators.V4Labels);
            hasWeapon = f.Flag("has_weapon");
            weapon = new WeaponFields(f);
            generatorMannable = f.Flag("generator_mannable");
            cellHasFriendlyMannable = f.Flag("cell_has_friendly_mannable");
            cellMannableIsMortar = f.Flag("cell_mannable_is_mortar");
            cellMannableIsMannedByOther = f.Flag("cell_mannable_is_manned_by_other");
            cellMannableHasSupply = f.Flag("cell_mannable_has_supply");
            cellMannableInRangeOfEnemy = f.Flag("cell_mannable_in_range_of_enemy");
            generatorGear = f.Flag("generator_gear");
            cellHasApparel = f.Flag("cell_has_apparel");
            cellHasOutfitStand = f.Flag("cell_has_outfit_stand");
            gearSharpArmorDelta = f.Linear("gear_sharp_armor_delta");
            gearBluntArmorDelta = f.Linear("gear_blunt_armor_delta");
            gearHeatArmorDelta = f.Linear("gear_heat_armor_delta");
            gearGivesShieldBelt = f.Flag("gear_gives_shield_belt");
            gearGivesUtilityPack = f.Flag("gear_gives_utility_pack");
            gearGivesVacsuit = f.Flag("gear_gives_vacsuit");
            gearEquipDelayNorm = f.Log1p("gear_equip_delay_norm");
            gearStandWeaponDpsDelta = f.Linear("gear_stand_weapon_dps_delta");
            gearStandWeaponEmp = f.Flag("gear_stand_weapon_emp");
        }

        public void Write(RowWriter row, in AbilityCellValues v)
        {
            row.RelPos(pos, v.Dx, v.Dz);
            row.MultiHot(generators, v.Generators);
            row.Flag(reachable, v.TravelTicks >= 0);
            row.Ticks(travelTicks, v.TravelTicks);
            row.Flag(standable, v.Standable);
            row.Flag(occupied, v.Occupied);
            row.Linear(cover, v.Cover);
            row.Log1p(enemyLos, v.EnemyLos);
            row.Linear(enemiesNear, v.EnemiesNear);
            row.Linear(alliesNear, v.AlliesNear);
            CandidateFields.Distance(row, hasEnemy, nearestEnemyDistance, v.NearestEnemyDistance);
            CandidateFields.Distance(row, hasTeammate, nearestTeammateDistance, v.NearestTeammateDistance);
            row.Flag(inSmoke, v.InSmoke);
            row.Flag(inFriendlyTurretArc, v.InFriendlyTurretArc);
            row.Flag(inHostileTurretArc, v.InHostileTurretArc);
            row.MultiHot(generatorsV4, (uint)v.Generators >> AbilityCellGenerators.V2Count);
            row.Flag(hasWeapon, v.Weapon.Present);
            weapon.Write(row, v.Weapon);
            row.Flag(generatorMannable, (v.Generators & AbilityCellGenerators.Bit(AbilityCellGenerator.Mannable)) != 0);
            row.Flag(cellHasFriendlyMannable, v.FriendlyMannable);
            row.Flag(cellMannableIsMortar, v.MannableIsMortar);
            row.Flag(cellMannableIsMannedByOther, v.MannableIsMannedByOther);
            row.Flag(cellMannableHasSupply, v.MannableHasSupply);
            row.Flag(cellMannableInRangeOfEnemy, v.MannableInRangeOfEnemy);
            row.Flag(generatorGear, (v.Generators & AbilityCellGenerators.Bit(AbilityCellGenerator.Gear)) != 0);
            row.Flag(cellHasApparel, v.Gear.Apparel);
            row.Flag(cellHasOutfitStand, v.Gear.OutfitStand);
            row.Linear(gearSharpArmorDelta, v.Gear.SharpDelta);
            row.Linear(gearBluntArmorDelta, v.Gear.BluntDelta);
            row.Linear(gearHeatArmorDelta, v.Gear.HeatDelta);
            row.Flag(gearGivesShieldBelt, v.Gear.GivesShieldBelt);
            row.Flag(gearGivesUtilityPack, v.Gear.GivesUtilityPack);
            row.Flag(gearGivesVacsuit, v.Gear.GivesVacsuit);
            row.Log1p(gearEquipDelayNorm, v.Gear.EquipTicks);
            row.Linear(gearStandWeaponDpsDelta, v.Gear.StandWeaponDpsDelta);
            row.Flag(gearStandWeaponEmp, v.Gear.StandWeaponEmp);
        }
    }

    /// <summary>Schema v4's weapon fields, which the ability and ability_cell families share (rwsim observation.cpp write_weapon).</summary>
    internal sealed class WeaponFields
    {
        private readonly FieldSlot ranged;
        private readonly FieldSlot range;
        private readonly FieldSlot dps;
        private readonly FieldSlot armorPenetration;

        public WeaponFields(FamilyBinding family)
        {
            ranged = family.Flag("weapon_ranged");
            range = family.Linear("weapon_range");
            dps = family.Log1p("weapon_dps");
            armorPenetration = family.Log1p("weapon_armor_penetration");
        }

        public void Write(RowWriter row, in WeaponValues v)
        {
            row.Flag(ranged, v.Ranged);
            row.Linear(range, v.Range);
            row.Log1p(dps, v.Dps);
            row.Log1p(armorPenetration, v.ArmorPenetration);
        }
    }
}

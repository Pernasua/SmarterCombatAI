using System;
using System.Linq;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class ActionFamiliesTests
    {
        [Theory]
        [InlineData("schema_v2.json")]
        [InlineData("schema_v4.json")]
        [InlineData("schema_v4_ce.json")]
        [InlineData("schema_v4_mount.json")]
        [InlineData("schema_v4_ce_mount.json")]
        [InlineData("schema_v4_gear.json")]
        [InlineData("schema_v4_ce_gear.json")]
        public void TheActionFamiliesBindEveryField(string file)
        {
            ObservationSchema schema = TestData.Schema(file);
            var binding = new SchemaBinding(schema);
            new CandidateFields(binding);
            new AbilityFields(binding);
            new AbilityCellFields(binding);

            Assert.Equal(new[] { "candidate", "ability", "ability_cell" },
                schema.Families.Select(f => f.Name).Where(n => !binding.UnclaimedFamilies().Contains(n)));
            binding.Verify(binding.UnclaimedFamilies());
        }

        [Fact]
        public void ACandidateRowWritesItsValuesThroughTheSchemasTransforms()
        {
            ObservationSchema schema = TestData.Schema("schema_v4.json");
            var buffers = new FrameBuffers(schema);
            var fields = new CandidateFields(new SchemaBinding(schema));
            var rows = new FamilySlots<int>(buffers, "candidate");
            rows.Add(0);
            int row = rows.Add(1);
            CandidateValues v = CandidateValues.Empty;
            v.Dx = 3;
            v.Dz = -4;
            v.TravelTicks = 120;
            v.Generators = (ushort)(CandidateGenerators.Bit(CandidateGenerator.Cover) | CandidateGenerators.Bit(CandidateGenerator.Random));
            v.Cover = 0.4f;
            v.EnemyLos = 2;
            v.CrossfireAngle = 90f;
            v.NearestTeammateDistance = 0f;
            v.AvoidWeight = 255;

            fields.Write(rows.Writer(row), v);

            SchemaFamily family = schema.Family("candidate");
            Func<string, int, float> at = (name, column) =>
                buffers.Features[family.RowFeatureOffset(row) + family.Field(name).Column + column];
            Assert.Equal(new[] { 3f * 0.025f, -4f * 0.025f, (float)RowWriter.Log1p(5.0), 0.6f, -0.8f },
                Enumerable.Range(0, 5).Select(c => at("pos", c)));
            Assert.Equal((float)RowWriter.Log1p((float)(120 * (1f / 60f))), at("travel_ticks", 0));
            Assert.Equal(1f, at("travel_ticks", 1));
            Assert.Equal(new[] { 0f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f }, Enumerable.Range(0, 12).Select(c => at("generators", c)));
            Assert.Equal(0.4f, at("cover", 0));
            Assert.Equal((float)Math.Log(3.0), at("enemy_los", 0), 6);
            Assert.Equal(90f * (1f / 180f), at("crossfire_angle", 0));
            // No enemy (-1): has_enemy 0 and log1p(0); a teammate on the cell (0): has_teammate 1.
            Assert.Equal(0f, at("has_enemy", 0));
            Assert.Equal(0f, at("nearest_enemy_distance", 0));
            Assert.Equal(1f, at("has_teammate", 0));
            Assert.Equal(0f, at("nearest_teammate_distance", 0));
            Assert.Equal(0f, at("has_vip", 0));
            Assert.Equal(1f, at("avoid_weight", 0), 6);
        }

        [Fact]
        public void AnAbilityRowSplitsItsEffectsAndShowsChargesAsTheSimDoes()
        {
            ObservationSchema v4 = TestData.Schema("schema_v4.json");
            ObservationSchema v2 = TestData.Schema("schema_v2.json");
            var values = new AbilityRowValues
            {
                Ready = true,
                HasLegalUse = true,
                UsesCharges = true,
                Charges = 1,
                MaxCharges = 4,
                TargetMode = TargetMode.PawnAlly,
                Effects = (ushort)(EffectFamilies.Bit(EffectFamily.Buff) | EffectFamilies.Bit(EffectFamily.HealOrTend)),
                HemogenCost = 0.2f,
            };

            float[] row4 = WriteAbility(v4, values);
            SchemaFamily family4 = v4.Family("ability");
            Assert.Equal(0.25f, row4[family4.Field("charges_left").Column]);
            Assert.Equal(1f, row4[family4.Field("target_mode").Column + 2]);
            Assert.Equal(1f, row4[family4.Field("effects").Column + 3]);
            Assert.Equal(1f, row4[family4.Field("effects_v4").Column]);
            Assert.Equal(0.2f, row4[family4.Field("hemogen_cost").Column]);

            // v2 shows only v2's twelve effect columns: the heal bit has no column there.
            float[] row2 = WriteAbility(v2, values);
            SchemaFamily family2 = v2.Family("ability");
            Assert.Equal(1f, row2.Skip(family2.Field("effects").Column).Take(12).Sum());

            Assert.Equal(1f, new AbilityRowValues { UsesCharges = false }.ChargesLeft);
            Assert.Equal(0f, new AbilityRowValues { UsesCharges = true, Charges = 0, MaxCharges = 0 }.ChargesLeft);
        }

        [Fact]
        public void AnAbilityCellShowsReachAndItsWeapon()
        {
            ObservationSchema schema = TestData.Schema("schema_v4.json");
            var buffers = new FrameBuffers(schema);
            var fields = new AbilityCellFields(new SchemaBinding(schema));
            var rows = new FamilySlots<int>(buffers, "ability_cell");
            int row = rows.Add(0);
            AbilityCellValues v = AbilityCellValues.Empty;
            v.Generators = (ushort)(AbilityCellGenerators.Bit(AbilityCellGenerator.Enemy) | AbilityCellGenerators.Bit(AbilityCellGenerator.Weapon));
            v.Weapon = new WeaponValues { Present = true, Ranged = true, Range = 30f, Dps = 9f, ArmorPenetration = 0.35f };

            fields.Write(rows.Writer(row), v);

            SchemaFamily family = schema.Family("ability_cell");
            Func<string, int, float> at = (name, column) =>
                buffers.Features[family.RowFeatureOffset(row) + family.Field(name).Column + column];
            Assert.Equal(0f, at("reachable", 0));
            Assert.Equal(0f, at("travel_ticks", 0));
            Assert.Equal(0f, at("travel_ticks", 1));
            Assert.Equal(1f, at("generators", 1));
            Assert.Equal(1f, at("generators_v4", 0));
            Assert.Equal(1f, at("has_weapon", 0));
            Assert.Equal(30f * 0.025f, at("weapon_range", 0));
            Assert.Equal((float)Math.Log(10.0), at("weapon_dps", 0), 6);
        }

        [Theory]
        [InlineData("schema_v4_mount.json")]
        [InlineData("schema_v4_ce_mount.json")]
        [InlineData("schema_v4_gear.json")]
        [InlineData("schema_v4_ce_gear.json")]
        public void MountSchemasEncodeSelfAbilityAndAbilityCellMountColumns(string file)
        {
            ObservationSchema schema = TestData.Schema(file);
            var buffers = new FrameBuffers(schema);
            var binding = new SchemaBinding(schema);
            var selfMount = new SelfMountFields(binding.Claim("self"));
            var abilityFields = new AbilityFields(binding);
            var cellFields = new AbilityCellFields(binding);

            var selfRows = new FamilySlots<int>(buffers, "self");
            selfMount.Write(selfRows.Writer(selfRows.Add(0)), new SelfMountValues
            {
                ManningTurret = true,
                TurretIsMortar = true,
                TurretReady = true,
                TurretReloading = false,
                TurretAmmo = 0.5f,
                TurretMinRange = 29.9f,
                TurretMaxRange = 500f,
                TurretForcedTarget = true,
                TurretSupply = true,
            });
            SchemaFamily selfFam = schema.Family("self");
            Func<string, float> selfAt = name => buffers.Features[selfFam.RowFeatureOffset(0) + selfFam.Field(name).Column];
            Assert.Equal(1f, selfAt("is_manning_turret"));
            Assert.Equal(1f, selfAt("manning_turret_is_mortar"));
            Assert.Equal(1f, selfAt("manning_turret_ready"));
            Assert.Equal(0f, selfAt("manning_turret_reloading"));
            Assert.Equal(0.5f, selfAt("manning_turret_ammo_frac"));
            Assert.Equal(29.9f * 0.025f, selfAt("manning_turret_min_range_norm"), 6);
            Assert.Equal(500f * 0.025f, selfAt("manning_turret_max_range_norm"), 6);
            Assert.Equal(1f, selfAt("manning_turret_has_forced_target"));
            Assert.Equal(1f, selfAt("manning_turret_supply_available"));

            var abRows = new FamilySlots<int>(buffers, "ability");
            abilityFields.Write(abRows.Writer(abRows.Add(0)), new AbilityRowValues { Ready = true, HasLegalUse = true, TargetMode = TargetMode.Cell, IsManTurret = true });
            abilityFields.Write(abRows.Writer(abRows.Add(1)), new AbilityRowValues { Ready = true, HasLegalUse = true, TargetMode = TargetMode.Cell, IsTargetTurret = true });
            SchemaFamily abFam = schema.Family("ability");
            Assert.Equal(1f, buffers.Features[abFam.RowFeatureOffset(0) + abFam.Field("is_man_turret").Column]);
            Assert.Equal(0f, buffers.Features[abFam.RowFeatureOffset(0) + abFam.Field("is_target_turret").Column]);
            Assert.Equal(0f, buffers.Features[abFam.RowFeatureOffset(1) + abFam.Field("is_man_turret").Column]);
            Assert.Equal(1f, buffers.Features[abFam.RowFeatureOffset(1) + abFam.Field("is_target_turret").Column]);

            var cellRows = new FamilySlots<int>(buffers, "ability_cell");
            AbilityCellValues cell = AbilityCellValues.Empty;
            cell.Generators = AbilityCellGenerators.Bit(AbilityCellGenerator.Mannable);
            cell.FriendlyMannable = true;
            cell.MannableIsMortar = true;
            cell.MannableIsMannedByOther = false;
            cell.MannableHasSupply = true;
            cell.MannableInRangeOfEnemy = true;
            cellFields.Write(cellRows.Writer(cellRows.Add(0)), cell);
            SchemaFamily cellFam = schema.Family("ability_cell");
            Func<string, float> cellAt = name => buffers.Features[cellFam.RowFeatureOffset(0) + cellFam.Field(name).Column];
            Assert.Equal(0f, cellAt("generators_v4"));
            Assert.Equal(1f, cellAt("generator_mannable"));
            Assert.Equal(1f, cellAt("cell_has_friendly_mannable"));
            Assert.Equal(1f, cellAt("cell_mannable_is_mortar"));
            Assert.Equal(0f, cellAt("cell_mannable_is_manned_by_other"));
            Assert.Equal(1f, cellAt("cell_mannable_has_supply"));
            Assert.Equal(1f, cellAt("cell_mannable_in_range_of_enemy"));
        }

        [Theory]
        [InlineData("schema_v4_gear.json", false)]
        [InlineData("schema_v4_ce_gear.json", true)]
        public void GearSchemasEncodeSelfAbilityAndAbilityCellGearColumns(string file, bool combatExtended)
        {
            ObservationSchema schema = TestData.Schema(file);
            var buffers = new FrameBuffers(schema);
            var binding = new SchemaBinding(schema);
            var selfGear = new SelfGearFields(binding.Claim("self"));
            var abilityFields = new AbilityFields(binding);
            var cellFields = new AbilityCellFields(binding);

            var selfRows = new FamilySlots<int>(buffers, "self");
            selfGear.Write(selfRows.Writer(selfRows.Add(0)), new SelfGearValues { SuitingUp = true, SuitUpTicksLeft = 120 });
            SchemaFamily selfFam = schema.Family("self");
            Func<string, int, float> selfAt = (name, c) => buffers.Features[selfFam.RowFeatureOffset(0) + selfFam.Field(name).Column + c];
            Assert.Equal(1f, selfAt("is_suiting_up", 0));
            Assert.Equal((float)RowWriter.Log1p(2.0), selfAt("suit_up_ticks_left", 0), 6);
            Assert.Equal(1f, selfAt("suit_up_ticks_left", 1));

            var abRows = new FamilySlots<int>(buffers, "ability");
            abilityFields.Write(abRows.Writer(abRows.Add(0)), new AbilityRowValues { Ready = true, TargetMode = TargetMode.Cell, IsWearApparel = true });
            abilityFields.Write(abRows.Writer(abRows.Add(1)), new AbilityRowValues { Ready = true, TargetMode = TargetMode.Cell, IsUseOutfitStand = true });
            SchemaFamily abFam = schema.Family("ability");
            Func<int, string, float> abAt = (row, name) => buffers.Features[abFam.RowFeatureOffset(row) + abFam.Field(name).Column];
            Assert.Equal(new[] { 1f, 0f, 0f, 1f },
                new[] { abAt(0, "is_wear_apparel"), abAt(0, "is_use_outfit_stand"), abAt(1, "is_wear_apparel"), abAt(1, "is_use_outfit_stand") });

            var cellRows = new FamilySlots<int>(buffers, "ability_cell");
            AbilityCellValues cell = AbilityCellValues.Empty;
            cell.Generators = AbilityCellGenerators.Bit(AbilityCellGenerator.Gear);
            cell.Gear.OutfitStand = true;
            cell.Gear.SetArmorDeltas(10f, 2f, 0.2f, combatExtended);
            cell.Gear.GivesShieldBelt = true;
            cell.Gear.EquipTicks = 300;
            cell.Gear.StandWeaponDpsDelta = 5f;
            cell.Gear.StandWeaponEmp = true;
            cellFields.Write(cellRows.Writer(cellRows.Add(0)), cell);
            SchemaFamily cellFam = schema.Family("ability_cell");
            Func<string, float> cellAt = name => buffers.Features[cellFam.RowFeatureOffset(0) + cellFam.Field(name).Column];
            Assert.Equal(0f, cellAt("generators_v4"));
            Assert.Equal(0f, cellAt("generator_mannable"));
            Assert.Equal(1f, cellAt("generator_gear"));
            Assert.Equal(0f, cellAt("cell_has_apparel"));
            Assert.Equal(1f, cellAt("cell_has_outfit_stand"));
            Assert.Equal(combatExtended ? 0.5f : 5f, cellAt("gear_sharp_armor_delta"), 6);
            Assert.Equal(combatExtended ? 0.02f : 1f, cellAt("gear_blunt_armor_delta"), 6);
            Assert.Equal(0.1f, cellAt("gear_heat_armor_delta"), 6);
            Assert.Equal(1f, cellAt("gear_gives_shield_belt"));
            Assert.Equal(0f, cellAt("gear_gives_utility_pack"));
            Assert.Equal(0f, cellAt("gear_gives_vacsuit"));
            Assert.Equal((float)RowWriter.Log1p(5.0), cellAt("gear_equip_delay_norm"), 6);
            Assert.Equal(0.5f, cellAt("gear_stand_weapon_dps_delta"), 6);
            Assert.Equal(1f, cellAt("gear_stand_weapon_emp"));
        }

        [Fact]
        public void GearIsAnUpgradeWhenSomeArmorRisesOrItGivesSomethingNew()
        {
            Assert.False(default(GearValues).Upgrade);
            var heavier = new GearValues { EquipTicks = 600 };
            heavier.SetArmorDeltas(-0.1f, 0f, 0f, combatExtended: false);
            Assert.False(heavier.Upgrade);
            heavier.SetArmorDeltas(-0.1f, 0f, 0.01f, combatExtended: false);
            Assert.True(heavier.Upgrade);
            Assert.True(new GearValues { GivesUtilityPack = true }.Upgrade);
            Assert.True(new GearValues { GivesVacsuit = true }.Upgrade);
            Assert.True(new GearValues { StandWeaponDpsDelta = 0.5f }.Upgrade);
            Assert.False(new GearValues { StandWeaponDpsDelta = -0.5f, StandWeaponEmp = true }.Upgrade);
        }

        private static float[] WriteAbility(ObservationSchema schema, AbilityRowValues values)
        {
            var buffers = new FrameBuffers(schema);
            var fields = new AbilityFields(new SchemaBinding(schema));
            var rows = new FamilySlots<int>(buffers, "ability");
            fields.Write(rows.Writer(rows.Add(0)), values);
            SchemaFamily family = schema.Family("ability");
            return buffers.Features.Skip(family.RowFeatureOffset(0)).Take(family.Width).ToArray();
        }
    }
}

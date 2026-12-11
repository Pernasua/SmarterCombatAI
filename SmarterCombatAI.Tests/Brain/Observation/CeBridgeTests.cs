using System;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Observation
{
    public class CeBridgeTests
    {
        [Fact]
        public void PawnAndVerbColumnsUseTheSimulatorScales()
        {
            ObservationSchema schema = TestData.Schema("schema_v4_ce.json");
            var binding = new SchemaBinding(schema);
            var frame = new FrameBuffers(schema);
            var pawns = new FamilySlots<int>(frame, "self");
            var verbs = new FamilySlots<int>(frame, "verb");
            pawns.Add(0);
            verbs.Place(2, 1);
            new CePawnFields(binding.Claim("self")).Write(pawns.Writer(0), new CePawnValues
            {
                Suppression = 2.5f,
                Magazine = 0.4f,
                Reserve = 3f,
                Crouching = true,
                Reloading = true,
                ReloadTicks = 120,
                Sharp = 8f,
                Blunt = 22f,
            });
            new CeVerbFields(binding.Claim("verb")).Write(verbs.Writer(2), 2, new CeVerbValues
            {
                Penetration = new CePenetration(10f, 32f),
                Recoil = 2f,
                AmmoCost = 3,
                Pellets = 8,
                SuppressionPower = 30f,
                Emp = true,
                HasAmmoForBurst = true,
            });

            float At(string family, int row, string field, int column = 0)
            {
                SchemaFamily f = schema.Family(family);
                return frame.Features[f.RowFeatureOffset(row) + f.Field(field).Column + column];
            }

            Assert.Equal(0.25f, At("self", 0, "suppression_frac"), 6);
            Assert.Equal(0.4f, At("self", 0, "mag_frac"), 6);
            Assert.Equal(1f, At("self", 0, "is_crouching"));
            Assert.Equal(1f, At("self", 0, "is_reloading"));
            Assert.Equal((float)Math.Log(4), At("self", 0, "reserve_ammo_frac"), 6);
            Assert.Equal((float)Math.Log(3), At("self", 0, "reload_ticks_left"), 6);
            Assert.Equal(0.4f, At("self", 0, "armor_sharp_rha"), 6);
            Assert.Equal(0.22f, At("self", 0, "armor_blunt_mpa"), 6);
            Assert.Equal(1f, At("verb", 2, "aim_mode", 2));
            Assert.Equal(0.5f, At("verb", 2, "penetration_rha"), 6);
            Assert.Equal(0.32f, At("verb", 2, "penetration_mpa"), 6);
            Assert.Equal(0.5f, At("verb", 2, "recoil_per_shot"), 6);
            Assert.Equal((float)Math.Log(4), At("verb", 2, "ammo_cost_per_burst"), 6);
            Assert.Equal((float)Math.Log(8), At("verb", 2, "pellet_count_log"), 6);
            Assert.Equal((float)Math.Log(1.3), At("verb", 2, "suppression_power"), 6);
            Assert.Equal(1f, At("verb", 2, "emp_flag"));
            Assert.Equal(1f, At("verb", 2, "has_ammo_for_burst"));
        }

        [Theory]
        [InlineData(0, "enemy", 0, CeAimMode.AimedShot)]
        [InlineData(61, "enemy", 15, CeAimMode.Snapshot)]
        [InlineData(66, "structure", 0, CeAimMode.SuppressFire)]
        [InlineData(159, "cell_target", 7, CeAimMode.None)]
        public void AttackOptionsDecodeTheSimulatorVerbSlots(int option, string family, int row, CeAimMode mode)
        {
            ActionLayout layout = TestData.Schema("schema_v4_ce.json").Actions;
            Assert.True(ActionSlots.TryAttack(layout, option, out SlotRef target, out string verbSlot));
            Assert.Equal(family, target.Family);
            Assert.Equal(row, target.Row);
            Assert.Equal(mode, CeAimModes.OfSlot(verbSlot));
            Assert.Equal(mode == CeAimMode.None ? "melee" : CeAimModes.Slots[option % 4], verbSlot);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AmmoOrdersEncodeTheirAlternatePenetrationAndDecodeSelf(bool reload)
        {
            ObservationSchema schema = TestData.Schema("schema_v4_ce.json");
            var frame = new FrameBuffers(schema);
            var abilities = new FamilySlots<int>(frame, "ability");
            abilities.Add(0);
            new AbilityFields(new SchemaBinding(schema)).Write(abilities.Writer(0), new AbilityRowValues
            {
                Ready = true,
                HasLegalUse = true,
                TargetMode = TargetMode.Self,
                IsReload = reload,
                IsAmmoSwitch = !reload,
                AltPenetrationSharp = 18f,
                AltPenetrationBlunt = 42f,
            });

            SchemaFamily family = schema.Family("ability");
            float At(string name) => frame.Features[family.RowFeatureOffset(0) + family.Field(name).Column];
            Assert.Equal(reload ? 1f : 0f, At("is_reload"));
            Assert.Equal(reload ? 0f : 1f, At("is_ammo_switch"));
            Assert.Equal(0.9f, At("alt_penetration_rha"), 6);
            Assert.Equal(0.42f, At("alt_penetration_mpa"), 6);
            Assert.True(ActionSlots.TryUseTarget(schema.Actions, 0, out SlotRef target));
            Assert.Equal("self", target.Family);
            Assert.Equal(0, target.Row);
        }
    }
}

using System;
using System.IO;
using SmarterCombatAI.Brain.Control;
using SmarterCombatAI.Brain.Observation;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public class CoverageListTests
    {
        [Theory]
        [InlineData("ConversionRitual", false, true, false)]
        [InlineData("AnimalWarcall", true, false, false)]
        [InlineData("SpineLaunch_Gorehulk", true, true, false, true)]
        [InlineData("ConsumeLeap_Devourer", true, true, false, true)]
        [InlineData("ModdedProjectile", true, true, false, true)]
        [InlineData("ModdedAcidSpit", true, true, true)]
        [InlineData("LongjumpMech", true, true, false)]
        public void OnlyUnrepresentedAttacksAvailableToNativeAiInterruptCombat(
            string ability, bool hostile, bool aiCanUse, bool handoff, bool observable = false)
        {
            Assert.Equal(handoff, CoverageList.Embedded.MissingAttack(ability, UsableSet.V4, hostile, aiCanUse, observable));
        }

        [Theory]
        [InlineData("schema_v4_gear.json", true)]
        [InlineData("schema_v4_ce_gear.json", true)]
        [InlineData("schema_v4_dlc.json", false)]
        [InlineData("schema_v4_ce_dlc.json", false)]
        public void PreDlcSchemasHandOffNativeDlcAbilitiesWhileDlcSchemasKeepControl(string schemaFile, bool expectedHandoff)
        {
            bool supportsNative = TestData.Schema(schemaFile).SupportsNativeAttacks;
            Assert.Equal(expectedHandoff,
                CoverageList.Embedded.MissingAttack("SpineLaunch_Gorehulk", UsableSet.V4, hostile: true, aiCanUse: true, observable: supportsNative));
            Assert.Equal(expectedHandoff,
                CoverageList.Embedded.MissingAttack("ConsumeLeap_Devourer", UsableSet.V4, hostile: true, aiCanUse: true, observable: supportsNative));
        }

        [Fact]
        public void ParsesSectionsAndMetadata()
        {
            const string text = "# comment\n@source_hash abc\n[races]\nHuman\n[things]\nGun_Revolver\n\n[hediffs]\nGunshot\n" +
                                "[abilities]\nSkip\n[genes]\nHemogenic\n";

            CoverageList list = CoverageList.Parse(new StringReader(text));

            Assert.Equal("abc", list.Meta("source_hash"));
            Assert.Equal("", list.Meta("missing"));
            Assert.True(list.Has(CoverageKind.Race, "Human"));
            Assert.False(list.Has(CoverageKind.Thing, "Human"));
            Assert.True(list.Has(CoverageKind.Thing, "Gun_Revolver"));
            Assert.True(list.Has(CoverageKind.Hediff, "Gunshot"));
            Assert.True(list.Has(CoverageKind.Ability, "Skip"));
            Assert.True(list.Has(CoverageKind.Gene, "Hemogenic"));
            Assert.False(list.Has(CoverageKind.Gene, null));
            Assert.Equal(1, list.Count(CoverageKind.Race));
        }

        [Fact]
        public void RefusesNamesOutsideASectionAndUnknownSections()
        {
            Assert.Throws<FormatException>(() => CoverageList.Parse(new StringReader("Human\n")));
            Assert.Throws<FormatException>(() => CoverageList.Parse(new StringReader("[weapons]\nGun_Revolver\n")));
        }

        [Fact]
        public void TheEmbeddedListIsTheSimulatorsVanillaPack()
        {
            CoverageList list = CoverageList.LoadEmbedded(typeof(CoverageListTests).Assembly);

            Assert.Equal("1.7.5028 rev893", list.Meta("game_version"));
            Assert.True(list.Has(CoverageKind.Race, "Human"));
            Assert.False(list.Has(CoverageKind.Race, "Muffalo"));
            Assert.False(list.Has(CoverageKind.Race, "Warg"));
            Assert.False(list.Has(CoverageKind.Race, "Mech_Constructoid"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Warg"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Bear_Grizzly"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Boomrat"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Boomalope"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Muffalo"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Wolf_Timber"));
            Assert.True(list.Has(CoverageKind.ManhunterRace, "Elephant"));
            Assert.True(list.Count(CoverageKind.ManhunterRace) >= 100);
            foreach (string name in new[] { "Militor", "Scyther", "Lancer", "Pikeman", "CentipedeGunner",
                "CentipedeBlaster", "CentipedeBurner", "Scorcher", "Tesseron", "Tunneler", "Cyclops",
                "Centurion", "Legionary" })
            {
                Assert.True(list.Has(CoverageKind.Race, "Mech_" + name), name);
            }
            Assert.True(list.Has(CoverageKind.Thing, "Gun_AssaultRifle"));
            Assert.True(list.Has(CoverageKind.Thing, "Apparel_ShieldBelt"));
            Assert.True(list.Has(CoverageKind.Thing, "GoJuice"));
            Assert.True(list.Has(CoverageKind.Hediff, "Gunshot"));
            Assert.True(list.Has(CoverageKind.Ability, "Skip"));
            Assert.True(list.Has(CoverageKind.Gene, "Hemogenic"));
            Assert.True(list.Count(CoverageKind.Thing) > 1000);
        }

        [Fact]
        public void TheEmbeddedListNamesTheAbilitiesTheBrainCanUsePerUsableSet()
        {
            CoverageList list = CoverageList.LoadEmbedded(typeof(CoverageListTests).Assembly);

            // rwsim env::ability_covered: the whole cast is simulated and an effect the schema shows.
            Assert.True(list.Has(CoverageKind.CoveredAbility, "Skip"));
            Assert.True(list.Has(CoverageKind.CoveredAbility, "Longjump"));
            Assert.True(list.Has(CoverageKind.CoveredAbility, "HellcatBurner"));
            Assert.True(list.SupportsAbility("EMPPulse", UsableSet.V4));
            Assert.True(list.SupportsAbility("SludgeSpew", UsableSet.V4));
            Assert.True(list.SupportsAbility("EggSpew", UsableSet.V4));
            Assert.False(list.SupportsAbility("ConsumeLeap_Devourer", UsableSet.V4));
            Assert.False(list.Has(CoverageKind.CoveredAbility, "Farskip"));
            Assert.False(list.Has(CoverageKind.CoveredAbility, "SolarPinhole"));

            // Coagulate's only effect is v4's heal_or_tend.
            Assert.False(list.Has(CoverageKind.CoveredAbility, "Coagulate"));
            Assert.True(list.Has(CoverageKind.CoveredAbilityV4, "Coagulate"));
            Assert.Equal(list.Count(CoverageKind.CoveredAbility) + 1, list.Count(CoverageKind.CoveredAbilityV4));
        }
    }
}

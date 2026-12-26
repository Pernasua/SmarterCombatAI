using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using SmarterCombatAI.Brain.Control;
using Xunit;

namespace SmarterCombatAI.Tests.Brain.Control
{
    public sealed class PawnPatchTests
    {
        private const string Brain = "comps/li[@Class='SmarterCombatAI.Control.CompProperties_BrainPawn']";
        private const string Tab = "inspectorTabs/li[.='SmarterCombatAI.Interface.ITab_Pawn_SCA']";

        [Fact]
        public void RootsKeepOtherEntriesAndReceiveEachRegistrationOnce()
        {
            var defs = PatchRaces("""
                <Defs>
                  <ThingDef Name="Human">
                    <race><intelligence>Humanlike</intelligence></race>
                    <inspectorTabs><li>ExistingTab</li></inspectorTabs>
                    <comps><li Class="Other" /></comps>
                  </ThingDef>
                  <AlienRace.ThingDef_AlienRace><race><intelligence>Humanlike</intelligence></race></AlienRace.ThingDef_AlienRace>
                  <ThingDef Name="BaseMechanoid"><comps /></ThingDef>
                  <ThingDef Name="Animal"><race><intelligence>Animal</intelligence></race><comps /></ThingDef>
                </Defs>
                """);

            foreach (XmlElement race in defs.SelectNodes("Defs/*[not(@Name='Animal')]"))
            {
                Assert.Equal(1, race.SelectNodes(Brain).Count);
                Assert.Equal(1, race.SelectNodes(Tab).Count);
            }
            XmlNode human = defs.SelectSingleNode("Defs/*[@Name='Human']");
            Assert.Equal("Other", human.SelectSingleNode("comps/li[1]/@Class").Value);
            Assert.Equal("ExistingTab", human.SelectSingleNode("inspectorTabs/li[1]").InnerText);
            Assert.Equal(0, defs.SelectNodes("Defs/*[@Name='Animal']/*/li").Count);
        }

        [Fact]
        public void IndirectHumanDescendantsKeepTheInheritedBrainAndTab()
        {
            var defs = PatchRaces("""
                <Defs>
                  <ThingDef ParentName="Bridge"><race><intelligence>Humanlike</intelligence></race><comps /></ThingDef>
                  <ThingDef Name="Bridge" Abstract="True" ParentName="Human" />
                  <ThingDef Name="Human"><race><intelligence>Humanlike</intelligence></race></ThingDef>
                </Defs>
                """);

            Assert.Equal(1, defs.SelectNodes("Defs/*/" + Brain).Count);
            Assert.Equal(1, defs.SelectNodes("Defs/*/" + Tab).Count);
            Assert.NotNull(defs.SelectSingleNode("Defs/*[@Name='Human']/" + Brain));
            Assert.NotNull(defs.SelectSingleNode("Defs/*[@Name='Human']/" + Tab));
        }

        [Fact]
        public void LocalRegistrationsDoNotDuplicateInheritedEntries()
        {
            var defs = PatchRaces("""
                <Defs>
                  <ThingDef Name="BaseMechanoid" />
                  <ThingDef Name="Walker" ParentName="BaseMechanoid" />
                  <ThingDef ParentName="Walker">
                    <comps>
                      <li Class="SmarterCombatAI.Control.CompProperties_BrainPawn" />
                      <li Class="Other" />
                    </comps>
                    <inspectorTabs>
                      <li>OtherTab</li>
                      <li>SmarterCombatAI.Interface.ITab_Pawn_SCA</li>
                    </inspectorTabs>
                  </ThingDef>
                </Defs>
                """);

            // RimWorld appends every child li to the parent's list.
            Assert.Equal(1, defs.SelectNodes("Defs/*/" + Brain).Count);
            Assert.Equal(1, defs.SelectNodes("Defs/*/" + Tab).Count);
            XmlNode child = defs.SelectSingleNode("Defs/*[@ParentName='Walker']");
            Assert.Equal("Other", child.SelectSingleNode("comps/li/@Class").Value);
            Assert.Equal("OtherTab", child.SelectSingleNode("inspectorTabs/li").InnerText);
        }

        [Fact]
        public void AReplacedListKeepsOneLocalEntryInItsOriginalPosition()
        {
            var defs = PatchRaces("""
                <Defs>
                  <ThingDef Name="BaseMechanoid" />
                  <ThingDef ParentName="BaseMechanoid">
                    <inspectorTabs Inherit="False">
                      <li>SmarterCombatAI.Interface.ITab_Pawn_SCA</li>
                      <li>OtherTab</li>
                      <li>SmarterCombatAI.Interface.ITab_Pawn_SCA</li>
                    </inspectorTabs>
                  </ThingDef>
                </Defs>
                """);

            XmlNode child = defs.SelectSingleNode("Defs/*[@ParentName='BaseMechanoid']");
            Assert.Equal(1, child.SelectNodes(Tab).Count);
            Assert.Equal("OtherTab", child.SelectSingleNode("inspectorTabs/li[2]").InnerText);
        }

        [Fact]
        public void AFullDefinitionReplacementStartsItsOwnRaceFamily()
        {
            var defs = PatchRaces("""
                <Defs>
                  <ThingDef Name="Human"><race><intelligence>Humanlike</intelligence></race></ThingDef>
                  <ThingDef ParentName="Human" Inherit="False"><race><intelligence>Humanlike</intelligence></race></ThingDef>
                  <ThingDef ParentName="Human" Inherit="False"><race><intelligence>Animal</intelligence></race><comps Inherit="False" /></ThingDef>
                </Defs>
                """);

            XmlNode human = defs.SelectSingleNode("Defs/*[@ParentName and race/intelligence='Humanlike']");
            Assert.Equal(1, human.SelectNodes(Brain).Count);
            Assert.Equal(1, human.SelectNodes(Tab).Count);
            Assert.Null(defs.SelectSingleNode("Defs/*[race/intelligence='Animal']/*/li"));
        }

        [Theory]
        [InlineData("False", "True", 1, 0)]
        [InlineData("true", "false", 0, 1)]
        [InlineData("FALSE", "FaLsE", 1, 1)]
        public void DescendantsOnlyRestoreListsTheyReplace(string comps, string tabs, int brains, int tactics)
        {
            var defs = PatchRaces($"""
                <Defs>
                  <ThingDef Name="BaseMechanoid"><comps /></ThingDef>
                  <ThingDef Name="Walker" ParentName="BaseMechanoid" />
                  <ThingDef ParentName="Walker">
                    <comps Inherit="{comps}"><li Class="Other" /></comps>
                    <inspectorTabs Inherit="{tabs}" />
                  </ThingDef>
                  <ThingDef ParentName="Unrelated"><comps Inherit="False" /></ThingDef>
                </Defs>
                """);

            XmlNode child = defs.SelectSingleNode("Defs/*[@ParentName='Walker']");
            Assert.Equal(brains, child.SelectNodes(Brain).Count);
            Assert.Equal(tactics, child.SelectNodes(Tab).Count);
            Assert.NotNull(child.SelectSingleNode("comps/li[@Class='Other']"));
            Assert.Null(defs.SelectSingleNode("Defs/*[@ParentName='Unrelated']/comps/li"));
        }

        private static XmlDocument PatchRaces(string input)
        {
            var defs = new XmlDocument();
            defs.LoadXml(input);
            var patch = new XmlDocument();
            patch.Load(TestData.PathOf("Patches/SCA_BrainPawn.xml"));
            XmlElement op = patch.DocumentElement["Operation"];
            Assert.True(PawnDefinitionPatch.Apply(defs, op["xpath"].InnerText, op["value"]));
            // Applying the patch again must leave one entry per list.
            Assert.True(PawnDefinitionPatch.Apply(defs, op["xpath"].InnerText, op["value"]));
            return defs;
        }

        [Fact]
        public void CustomHumanTreeGetsOnlyOurSubtreeAfterEmergencies()
        {
            var defs = XDocument.Parse("""
                <Defs>
                  <ThingDef><defName>Human</defName><race><intelligence>Humanlike</intelligence><thinkTreeMain>Custom</thinkTreeMain></race></ThingDef>
                  <ThinkTreeDef>
                    <defName>Custom</defName>
                    <thinkRoot Class="ThinkNode_Priority">
                      <subNodes>
                        <li Class="AlienEmergency" />
                        <li Class="ThinkNode_ConditionalDrafted" />
                        <li Class="AlienWork" />
                      </subNodes>
                    </thinkRoot>
                  </ThinkTreeDef>
                </Defs>
                """);
            var patch = XDocument.Load(TestData.PathOf("Patches/SCA_CustomRaceThinkTree.xml"));
            XElement operation = patch.Root.Element("Operation");
            string selector = operation.Element("xpath").Value;
            XElement race = defs.Root.Element("ThingDef").Element("defName");
            race.Value = "UnrelatedAlien";
            Assert.Empty(defs.XPathSelectElements(selector));
            race.Value = "Human";
            XElement anchor = Assert.Single(defs.XPathSelectElements(selector));
            anchor.AddBeforeSelf(operation.Element("value").Elements());

            var jobs = anchor.Parent.Elements().ToArray();
            Assert.Equal("AlienEmergency", jobs[0].Attribute("Class").Value);
            Assert.Equal("SCA_BrainControl", jobs[1].Element("treeDef").Value);
            Assert.Equal("ThinkNode_ConditionalDrafted", jobs[2].Attribute("Class").Value);
            Assert.Empty(defs.XPathSelectElements(selector));

            var tag = new XElement("li", new XAttribute("Class", "ThinkNode_SubtreesByTag"),
                new XElement("insertTag", "Humanlike_PostMentalState"));
            jobs[1].ReplaceWith(tag);
            Assert.Empty(defs.XPathSelectElements(selector));
            tag.Remove();
            anchor.Remove();
            Assert.Empty(defs.XPathSelectElements(selector));
        }
    }
}

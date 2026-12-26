using System.Xml;
using SmarterCombatAI.Brain.Control;
using Verse;

namespace SmarterCombatAI.Control
{
    public sealed class PatchOperationPawnLists : PatchOperationPathed
    {
        public XmlContainer value;

        protected override bool ApplyWorker(XmlDocument xml) =>
            PawnDefinitionPatch.Apply(xml, xpath, value.node);
    }
}

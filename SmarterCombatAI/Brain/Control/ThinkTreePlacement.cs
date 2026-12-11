using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Control
{
    internal static class ThinkTreePlacement
    {
        internal static int AfterEmergencies(IEnumerable<string> nodeTypes)
        {
            int index = 0;
            int afterEmergency = 0;
            foreach (string type in nodeTypes)
            {
                if (type == "ThinkNode_ConditionalDrafted") return index;
                if (type.Contains("MentalState", StringComparison.Ordinal) ||
                    type.Contains("Downed", StringComparison.Ordinal) ||
                    type.Contains("Burning", StringComparison.Ordinal) ||
                    type.Contains("FleeDanger", StringComparison.Ordinal))
                    afterEmergency = index + 1;
                index++;
            }
            return afterEmergency;
        }
    }
}

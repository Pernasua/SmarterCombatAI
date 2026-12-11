using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    public enum CeAimMode : byte
    {
        None,
        AimedShot,
        Snapshot,
        SuppressFire,
    }

    public static class CeAimModes
    {
        public static IReadOnlyList<string> Slots { get; } =
            new[] { "aimed_shot", "snapshot", "suppress_fire", "melee" };

        public static CeAimMode OfSlot(string slot)
        {
            switch (slot)
            {
                case "aimed_shot": return CeAimMode.AimedShot;
                case "snapshot": return CeAimMode.Snapshot;
                case "suppress_fire": return CeAimMode.SuppressFire;
                default: return CeAimMode.None;
            }
        }
    }
}

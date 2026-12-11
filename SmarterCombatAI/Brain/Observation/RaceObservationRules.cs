namespace SmarterCombatAI.Brain.Observation
{
    internal static class RaceObservationRules
    {
        internal static bool ImmuneToVacuum(bool mechanoid, bool flesh) => mechanoid || !flesh;

        internal static float OrganicHealthValue(bool flesh, float value) => flesh ? value : 0f;

        internal static float BodySize(float value) => float.IsFinite(value) ? value : 0f;
    }
}

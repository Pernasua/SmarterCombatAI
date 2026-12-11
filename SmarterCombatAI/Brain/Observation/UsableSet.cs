namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The usables a schema's ability rows show (rwsim env/usable.hpp UsableSet): Base in schemas v2
    /// and v3_ce; V4 in v4 and v4_ce, which also cover the abilities whose only effect v4 shows
    /// (Coagulate's heal_or_tend) and list the drafted orders and the weapon orders.
    /// </summary>
    public enum UsableSet : byte
    {
        Base,
        V4,
    }

    public static class UsableSets
    {
        /// <summary>V4 for a schema holding the fields schema version 4 added (v4, v4_ce), else Base.</summary>
        public static UsableSet Of(ObservationSchema schema)
        {
            foreach (SchemaFamily family in schema.Families)
            {
                foreach (SchemaField field in family.Fields)
                {
                    if (field.SinceVersion == 4)
                    {
                        return UsableSet.V4;
                    }
                }
            }

            return UsableSet.Base;
        }
    }
}

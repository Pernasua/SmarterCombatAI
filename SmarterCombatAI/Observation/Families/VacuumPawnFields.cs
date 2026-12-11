using SmarterCombatAI.Brain.Observation;
using Verse;

namespace SmarterCombatAI.Observation.Families
{
    internal sealed class VacuumPawnFields
    {
        private readonly FieldSlot vacuum;
        private readonly FieldSlot resistance;
        private readonly FieldSlot exposure;

        internal VacuumPawnFields(FamilyBinding family)
        {
            vacuum = family.Linear("vacuum");
            resistance = family.Linear("vacuum_resistance");
            exposure = family.Linear("vacuum_exposure");
        }

        internal void Write(RowWriter row, Pawn pawn)
        {
            if (!vacuum.Present || !pawn.Spawned || !PawnReader.InVacuum(pawn.Map)) return;
            row.Linear(vacuum, pawn.Position.GetVacuum(pawn.Map));
            row.Linear(resistance, PawnReader.VacuumResistance(pawn));
            row.Linear(exposure, PawnReader.VacuumExposure(pawn));
        }
    }
}

using SmarterCombatAI.Brain;
using Verse;

namespace SmarterCombatAI.Control
{
    /// <summary>
    /// The slot maps of one decision's observation (sca-obs-entities' ObservationFrame), which the
    /// actuator reads to turn the network's action into game targets. Rows are named by the
    /// schema's families, as its <see cref="ActionLayout"/> names them: "candidate" (Move),
    /// "enemy", "structure" and "cell_target" (Attack's target slots), "self", "teammate", "enemy"
    /// and "ability_cell" (Use ability's first targets) and "ability_cell" (its destinations).
    /// </summary>
    public interface IDecisionSlots
    {
        /// <summary>The deciding pawn.</summary>
        Pawn Pawn { get; }

        /// <summary>The schema the observation follows.</summary>
        ObservationSchema Schema { get; }

        /// <summary>The decision's action mask, laid out by <see cref="ObservationSchema.Actions"/>.</summary>
        byte[] ActionMask { get; }

        /// <summary>
        /// The game target of a family's row: a pawn or thing, or a cell for "candidate",
        /// "cell_target" and "ability_cell"; the deciding pawn for "self". Invalid for an empty row.
        /// </summary>
        LocalTargetInfo Target(string family, int row);

        /// <summary>The pawn's verb in an Attack verb slot ("primary", "melee"), null for an empty slot.</summary>
        Verb VerbOf(string slotName);

        /// <summary>The usable behind an ability row; false for an empty row.</summary>
        bool TryGetUsable(int row, out BrainUsable usable);
    }
}

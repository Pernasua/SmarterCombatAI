using System;
using System.Collections.Generic;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// One decision's observation in the live game: the schema's feature buffer, token mask and action
    /// mask (<see cref="Buffers"/>), and the slot maps that tie each row back to the game, which the
    /// actuator reads through <see cref="IDecisionSlots"/>. Rows are named by the schema's families:
    /// <list type="bullet">
    /// <item>self and context: the deciding pawn;</item>
    /// <item>verb: the pawn's verb in each Attack verb slot, a row at its slot ("primary", "melee");</item>
    /// <item>teammate and enemy: pawns;</item>
    /// <item>structure: buildings, and hazard: the thing a hazard is, or the cell of an area (a smoke
    /// cloud's centre, a raised wall's);</item>
    /// <item>cell_target, candidate and ability_cell: cells;</item>
    /// <item>ability: the usable behind each row.</item>
    /// </list>
    /// Made once per schema and reused for every decision: <see cref="Begin"/> clears it.
    /// </summary>
    public sealed class ObservationFrame : IDecisionSlots
    {
        public ObservationFrame(ObservationSchema schema)
        {
            Buffers = new FrameBuffers(schema ?? throw new ArgumentNullException(nameof(schema)));
            Self = new FamilySlots<Pawn>(Buffers, "self");
            Context = new FamilySlots<Pawn>(Buffers, "context");
            Verbs = new FamilySlots<Verb>(Buffers, "verb");
            Teammates = new FamilySlots<Pawn>(Buffers, "teammate");
            Enemies = new FamilySlots<Pawn>(Buffers, "enemy");
            Structures = new FamilySlots<Thing>(Buffers, "structure");
            Hazards = new FamilySlots<LocalTargetInfo>(Buffers, "hazard");
            CellTargets = new FamilySlots<IntVec3>(Buffers, "cell_target");
            Candidates = new FamilySlots<IntVec3>(Buffers, "candidate");
            Abilities = new FamilySlots<BrainUsable>(Buffers, "ability");
            AbilityCells = new FamilySlots<IntVec3>(Buffers, "ability_cell");
        }

        public ObservationSchema Schema => Buffers.Schema;

        public FrameBuffers Buffers { get; }

        public float[] Features => Buffers.Features;

        public byte[] TokenMask => Buffers.TokenMask;

        public byte[] ActionMask => Buffers.ActionMask;

        /// <summary>The deciding pawn.</summary>
        public Pawn Pawn { get; private set; }

        /// <summary>The game tick the observation was built at.</summary>
        public int Tick { get; private set; }

        public FamilySlots<Pawn> Self { get; }

        public FamilySlots<Pawn> Context { get; }

        public FamilySlots<Verb> Verbs { get; }

        public FamilySlots<Pawn> Teammates { get; }

        public FamilySlots<Pawn> Enemies { get; }

        public FamilySlots<Thing> Structures { get; }

        public FamilySlots<LocalTargetInfo> Hazards { get; }

        public FamilySlots<IntVec3> CellTargets { get; }

        public FamilySlots<IntVec3> Candidates { get; }

        public FamilySlots<BrainUsable> Abilities { get; }

        public FamilySlots<IntVec3> AbilityCells { get; }

        /// <summary>Reachable cells drawn by CandidateGenerator.Random for this decision (live replay parity).</summary>
        public List<IntVec3> RandomCandidates { get; } = new List<IntVec3>(CandidateGenerators.RankedPerGenerator);

        /// <summary>Clears the frame for a decision of the pawn at the tick.</summary>
        public void Begin(Pawn pawn, int tick)
        {
            Buffers.Clear();
            Self.Clear();
            Context.Clear();
            Verbs.Clear();
            Teammates.Clear();
            Enemies.Clear();
            Structures.Clear();
            Hazards.Clear();
            CellTargets.Clear();
            Candidates.Clear();
            Abilities.Clear();
            AbilityCells.Clear();
            RandomCandidates.Clear();
            Pawn = pawn;
            Tick = tick;
        }

        internal void CopyFrom(ObservationFrame source)
        {
            Buffers.CopyFrom(source.Buffers);
            Self.CopyFrom(source.Self);
            Context.CopyFrom(source.Context);
            Verbs.CopyFrom(source.Verbs);
            Teammates.CopyFrom(source.Teammates);
            Enemies.CopyFrom(source.Enemies);
            Structures.CopyFrom(source.Structures);
            Hazards.CopyFrom(source.Hazards);
            CellTargets.CopyFrom(source.CellTargets);
            Candidates.CopyFrom(source.Candidates);
            Abilities.CopyFrom(source.Abilities);
            AbilityCells.CopyFrom(source.AbilityCells);
            Pawn = source.Pawn;
            Tick = source.Tick;
        }

        internal void ReleaseReferences()
        {
            Self.Clear();
            Context.Clear();
            Verbs.Clear();
            Teammates.Clear();
            Enemies.Clear();
            Structures.Clear();
            Hazards.Clear();
            CellTargets.Clear();
            Candidates.Clear();
            Abilities.Clear();
            AbilityCells.Clear();
            Pawn = null;
        }

        public LocalTargetInfo Target(string family, int row)
        {
            switch (family)
            {
                case "self": return Self.Has(row) ? new LocalTargetInfo(Self[row]) : LocalTargetInfo.Invalid;
                case "teammate": return Teammates.Has(row) ? new LocalTargetInfo(Teammates[row]) : LocalTargetInfo.Invalid;
                case "enemy": return Enemies.Has(row) ? new LocalTargetInfo(Enemies[row]) : LocalTargetInfo.Invalid;
                case "structure": return Structures.Has(row) ? new LocalTargetInfo(Structures[row]) : LocalTargetInfo.Invalid;
                case "hazard": return Hazards.Has(row) ? Hazards[row] : LocalTargetInfo.Invalid;
                case "cell_target": return CellTargets.Has(row) ? new LocalTargetInfo(CellTargets[row]) : LocalTargetInfo.Invalid;
                case "candidate": return Candidates.Has(row) ? new LocalTargetInfo(Candidates[row]) : LocalTargetInfo.Invalid;
                case "ability_cell": return AbilityCells.Has(row) ? new LocalTargetInfo(AbilityCells[row]) : LocalTargetInfo.Invalid;
                default: throw new ArgumentException("no family " + family + " has game targets", nameof(family));
            }
        }

        /// <summary>The verb of a verb slot by the schema's name; a verb row sits at its slot's index.</summary>
        public Verb VerbOf(string slotName)
        {
            int row = -1;
            for (int i = 0; i < Schema.Actions.VerbSlots.Count; i++)
            {
                if (Schema.Actions.VerbSlots[i] == slotName)
                {
                    row = i;
                    break;
                }
            }

            if (row < 0)
            {
                throw new ArgumentException("the schema has no verb slot " + slotName, nameof(slotName));
            }

            return Verbs[row];
        }

        public bool TryGetUsable(int row, out BrainUsable usable)
        {
            usable = Abilities[row];
            return Abilities.Has(row);
        }
    }
}

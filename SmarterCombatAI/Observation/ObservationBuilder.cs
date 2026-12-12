using System;
using System.Collections.Generic;
using System.Diagnostics;
using SmarterCombatAI.Brain;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using SmarterCombatAI.Observation.Families;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// Builds one decision's observation from the live game (rwsim env ObservationBuilder::build), in
    /// the simulator's stage order: the decision context (teammates, enemies, verb slots, the travel
    /// flood, role and objectives), the targets (structures, cell targets), the slot maps, the
    /// candidates, the action mask (the Attack part, then the kinds and Move), the ability rows and
    /// cells with the Use ability mask, then the entity rows. The builder reuses its frame and
    /// scratch buffers across decisions.
    /// </summary>
    /// <remarks>
    /// The schema is checked when the builder is made: every field of every family with rows must have
    /// a producer, or the constructor throws <see cref="SchemaBindingException"/>.
    /// </remarks>
    public sealed class ObservationBuilder : IDisposable
    {
        private readonly SelfFamily self;
        private readonly ContextFamily context;
        private readonly VerbFamily verbs;
        private readonly TeammateFamily teammates;
        private readonly EnemyFamily enemies;
        private readonly StructureFamily structures;
        private readonly HazardFamily hazards;
        private readonly CellTargetFamily cellTargets;
        private readonly SightCache sight = new SightCache();
        private readonly CandidateStage candidates;
        private readonly AbilityRowStage abilities;

        public ObservationBuilder(ObservationSchema schema)
        {
            Schema = schema ?? throw new ArgumentNullException(nameof(schema));
            if (UsesCombatExtended && !CeDetector.CodeLoaded)
            {
                throw new SchemaBindingException("The selected model requires the Combat Extended integration.");
            }

            Frame = new ObservationFrame(schema);
            UsableSet = UsableSets.Of(schema);
            var binding = new SchemaBinding(schema);
            self = new SelfFamily(binding);
            context = new ContextFamily(binding);
            verbs = new VerbFamily(binding);
            teammates = new TeammateFamily(binding);
            enemies = new EnemyFamily(binding);
            structures = new StructureFamily(binding);
            hazards = new HazardFamily(binding);
            cellTargets = new CellTargetFamily(binding);
            candidates = new CandidateStage(binding, sight);
            abilities = new AbilityRowStage(binding, sight);
            binding.Verify();
        }

        public ObservationSchema Schema { get; }

        internal bool UsesCombatExtended => Schema.Actions.VerbSlots.Count == CeAimModes.Slots.Count;

        internal bool SupportsManning => Schema.Version >= 10;

        /// <summary>Schemas v4_gear (12) and v4_ce_gear (13): the wear and outfit-swap orders and the suit-up fields.</summary>
        internal bool SupportsGear => Schema.Version >= 12;

        /// <summary>The frame every build writes into, reused.</summary>
        public ObservationFrame Frame { get; }

        /// <summary>The last build's decision context.</summary>
        public DecisionContext Context { get; } = new DecisionContext();

        /// <summary>The last build's structures and cell targets.</summary>
        public Targets Targets { get; } = new Targets();

        /// <summary>The usables the schema's ability rows show.</summary>
        public UsableSet UsableSet { get; }

        /// <summary>The last build's deciding pawn's main attack (rwsim my_weapon).</summary>
        public WeaponSummary MyWeapon { get; private set; }

        /// <summary>The last build's deciding pawn's overall armor (rwsim my_armor).</summary>
        public ArmorRatings MyArmor { get; private set; }

        internal CePawnValues MyCeState { get; private set; }

        /// <summary>A usable list the families reuse (ready_abilities_count).</summary>
        internal List<BrainUsable> UsableScratch { get; } = new List<BrainUsable>(16);

        /// <summary>The last build's time per stage, in Stopwatch ticks (the cost readout and the in-game checks).</summary>
        public BuildTimes LastTimes { get; private set; }

        /// <summary>Record each field's raw value beside its columns (review dumps); off in play.</summary>
        public bool RecordRawValues
        {
            get => Frame.Buffers.Raw != null;
            set => Frame.Buffers.Raw = value ? Frame.Buffers.Raw ?? new RawValues(Schema) : null;
        }

        /// <summary>Builds the pawn's observation at the current tick into <see cref="Frame"/>.</summary>
        public ObservationFrame Build(Pawn pawn)
        {
            if (pawn?.MapHeld == null)
            {
                throw new ArgumentException("the pawn is on no map", nameof(pawn));
            }

            long start = Stopwatch.GetTimestamp();
            Frame.Begin(pawn, Find.TickManager.TicksGame);
            Context.Build(pawn);
            Targets.Collect(Context);
            FillSlots();
            MyWeapon = PawnReader.Weapon(pawn);
            if (UsesCombatExtended)
            {
                MyWeapon = CeDetector.Api.Weapon(Context.Primary.Verb, MyWeapon);
                MyCeState = CeDetector.Api.PawnState(pawn, Context.Primary.Verb, true);
                MyArmor = CeDetector.Api.ArmorRatingsOf(pawn, MyCeState);
            }
            else
            {
                MyArmor = PawnReader.Armor(pawn);
            }
            long contextDone = Stopwatch.GetTimestamp();
            candidates.Build(this);
            long candidatesDone = Stopwatch.GetTimestamp();
            AttackMask.Fill(Context, Targets, Frame);
            ActionMasks.Write(Context, Frame);
            long masksDone = Stopwatch.GetTimestamp();
            abilities.Build(this);
            long abilitiesDone = Stopwatch.GetTimestamp();
            self.Write(this);
            context.Write(this);
            verbs.Write(this);
            teammates.Write(this);
            enemies.Write(this);
            structures.Write(this);
            hazards.Write(this);
            cellTargets.Write(this);
            LastTimes = new BuildTimes
            {
                Context = contextDone - start,
                Candidates = candidatesDone - contextDone,
                Masks = masksDone - candidatesDone,
                Abilities = abilitiesDone - masksDone,
                Rows = Stopwatch.GetTimestamp() - abilitiesDone,
            };
            return Frame;
        }

        public void Dispose()
        {
            Context.Dispose();
        }

        private void FillSlots()
        {
            Pawn pawn = Context.Pawn;
            Frame.Self.Add(pawn);
            Frame.Context.Add(pawn);
            IReadOnlyList<string> verbSlots = Schema.Actions.VerbSlots;
            for (int i = 0; i < verbSlots.Count; i++)
            {
                VerbSlot slot = Context.SlotNamed(verbSlots[i]);
                if (slot.Present)
                {
                    Frame.Verbs.Place(i, slot.Verb);
                }
            }

            for (int i = 0; i < Context.Teammates.Count && i < Frame.Teammates.Capacity; i++)
            {
                Frame.Teammates.Add(Context.Teammates[i]);
            }

            for (int i = 0; i < Context.Enemies.Count && i < Frame.Enemies.Capacity; i++)
            {
                Frame.Enemies.Add(Context.Enemies[i]);
            }

            for (int i = 0; i < Targets.StructureRows && i < Frame.Structures.Capacity; i++)
            {
                Frame.Structures.Add(Targets.Structures[i].Thing);
            }

            for (int i = 0; i < Targets.Cells.Count && i < Frame.CellTargets.Capacity; i++)
            {
                Frame.CellTargets.Add(Targets.Cells[i].Cell);
            }
        }
    }

    /// <summary>One build's time per stage, in Stopwatch ticks (Stopwatch.Frequency a second).</summary>
    public struct BuildTimes
    {
        /// <summary>The decision context (with the travel flood), the targets, the slot maps and the pawn's weapon and armor.</summary>
        public long Context;

        public long Candidates;

        /// <summary>The Attack part, the kinds and the Move rows.</summary>
        public long Masks;

        /// <summary>The ability rows, the ability cells and the Use ability part.</summary>
        public long Abilities;

        /// <summary>The entity families' rows.</summary>
        public long Rows;

        public long Total => Context + Candidates + Masks + Abilities + Rows;
    }
}

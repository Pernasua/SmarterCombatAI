using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain.Observation;
using SmarterCombatAI.Control;
using SmarterCombatAI.Observation.Families;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Observation
{
    /// <summary>
    /// The candidate family: the cells a Move may choose and their features (rwsim
    /// env/candidates.cpp, line for line on the game's own functions). Row 0 is the pawn's cell;
    /// twelve generators propose the rest from the pool of standable cells the travel flood reaches
    /// inside the allowed area and no other standing pawn holds, each ranking its cells, and the
    /// rows take each generator's next cell in turn under its quota until the tier's max_candidates.
    /// Made once per schema with the observation builder; reused for every decision.
    /// </summary>
    internal sealed class CandidateStage
    {
        private readonly CandidateFields fields;
        private readonly SightCache sight;

        // The pool: every candidate cell the generators may propose, in map index order.
        private readonly List<PoolCell> pool = new List<PoolCell>();
        private readonly List<int> nearPoolIndices = new List<int>(512);
        private float[] poolCover = new float[CandidateGenerators.Threats * 256];
        private int[] poolIndex = new int[0];
        private int[] poolCellIndices = new int[256];
        private int poolCellCount;
        private bool poolBuilt;

        private readonly List<Threat> threats = new List<Threat>(CandidateGenerators.Threats);
        private readonly CellShots.ShooterProfile[] threatShotProfiles = new CellShots.ShooterProfile[CandidateGenerators.Threats];
        private readonly HashSet<IntVec3> activeReservedCells = new HashSet<IntVec3>();
        private readonly List<MeleeFight> fights = new List<MeleeFight>();
        private readonly List<TurretArc> turrets = new List<TurretArc>();
        private readonly List<IntVec3> crossfireRefs = new List<IntVec3>();
        private readonly List<Pawn> standing = new List<Pawn>();
        private readonly List<int>[] ranked = new List<int>[CandidateGenerators.Count];
        private readonly RankedCells ranker = new RankedCells();
        private readonly List<ScoredPool>[] breachKinds = { new List<ScoredPool>(), new List<ScoredPool>(), new List<ScoredPool>() };
        private readonly List<CandidatePick> picks = new List<CandidatePick>(32);
        private readonly int[] next = new int[CandidateGenerators.Count];
        private readonly int[] taken = new int[CandidateGenerators.Count];
        private readonly Dictionary<Thing, int> structureIndex = new Dictionary<Thing, int>();

        private ObservationBuilder currentBuilder;
        private DecisionContext ctx;
        private ObservationFrame currentFrame;
        private Targets targets;
        private WeaponSummary myWeapon;
        private Map map;
        private Pawn me;
        private Verb ranged;
        private bool hasArea;
        private IntVec3 areaCenter;
        private float areaRadius;
        private Pawn crossfireTarget;
        private float crossfireReach;
        private float crossfireMinReach;

        public CandidateStage(SchemaBinding binding, SightCache sight)
        {
            fields = new CandidateFields(binding);
            this.sight = sight;
            for (int g = 0; g < ranked.Length; g++)
            {
                ranked[g] = new List<int>(12);
            }
        }

        /// <summary>
        /// Fills the frame's candidate rows (cells in the slot map, features in the buffer) for the
        /// builder's pawn: none for a pawn off the map, only row 0 for a pawn that cannot act. Reads
        /// the builder's context, targets and weapon summary.
        /// </summary>
        public void Build(ObservationBuilder builder)
        {
            DecisionContext context = builder.Context;
            ObservationFrame frame = builder.Frame;
            currentBuilder = builder;
            ctx = context;
            currentFrame = frame;
            targets = builder.Targets;
            myWeapon = builder.MyWeapon;
            map = context.Map;
            me = context.Pawn;
            if (me == null || !me.Spawned)
            {
                return;
            }

            sight.Sync(map, context.Tick);
            ranged = context.Primary.Present ? context.Primary.Verb : null;
            hasArea = BrainControl.TryGetAllowedArea(me, out areaCenter, out areaRadius);
            structureIndex.Clear();
            for (int i = 0; i < targets.Structures.Count; i++)
            {
                structureIndex[targets.Structures[i].Thing] = i;
            }

            pool.Clear();
            nearPoolIndices.Clear();
            poolBuilt = false;
            for (int g = 0; g < ranked.Length; g++)
            {
                ranked[g].Clear();
            }

            CollectThreats();
            Array.Clear(threatShotProfiles, 0, threats.Count);
            CollectActiveReservations();
            CollectTurrets();
            fights.Clear();
            crossfireTarget = null;
            crossfireRefs.Clear();
            standing.Clear();
            foreach (Pawn enemy in context.Enemies)
            {
                if (!enemy.Downed)
                {
                    standing.Add(enemy);
                }
            }

            picks.Clear();
            picks.Add(new CandidatePick
            {
                Pool = -1,
                Generator = CandidateGenerator.Current,
                Generators = CandidateGenerators.Bit(CandidateGenerator.Current),
            });
            if (context.CanAct)
            {
                BuildPool();
                picks[0] = new CandidatePick { Pool = PoolOf(me.Position), Generator = CandidateGenerator.Current, Generators = picks[0].Generators };
                Cover();
                FiringLine();
                Peek();
                Kite();
                Support();
                Crossfire();
                Breach();
                Retreat();
                Guard();
                Objective();
                Random();
                int rows = frame.Candidates.Capacity;
                CandidateSelection.Select(ranked, context.Tier.MaxCandidates, rows, picks, next, taken,
                    BreathableRetreat());
            }

            for (int i = 0; i < picks.Count && i < frame.Candidates.Capacity; i++)
            {
                IntVec3 cell = picks[i].Pool >= 0 ? pool[picks[i].Pool].Cell : me.Position;
                int row = frame.Candidates.Add(cell);
                CandidateValues values = Features(cell);
                if (builder.UsesCombatExtended) CeDetector.Api.Candidate(me.Map, cell, ref values);
                values.Generators = picks[i].Generators;
                if (builder.Schema.Version >= 8 && PawnReader.InVacuum(map)) values.Vacuum = cell.GetVacuum(map);
                fields.Write(frame.Candidates.Writer(row), values);
            }
        }

        private int BreathableRetreat()
        {
            if (!PawnReader.InVacuum(map) || me.Position.GetVacuum(map) < 0.5f ||
                PawnReader.VacuumExposure(me) <= 0f || PawnReader.VacuumResistance(me) >= 1f) return -1;
            int best = -1;
            for (int i = 0; i < pool.Count; i++)
            {
                if ((best < 0 || pool[i].Travel < pool[best].Travel) && pool[i].Cell.GetVacuum(map) < 0.5f) best = i;
            }
            return best;
        }

        private void CollectThreats()
        {
            threats.Clear();
            foreach (Pawn enemy in ctx.Enemies)
            {
                if (enemy.Downed)
                {
                    continue;
                }

                if (threats.Count >= CandidateGenerators.Threats)
                {
                    break;
                }

                var threat = new Threat { Pawn = enemy, Range = 1.42f };
                Verb verb = enemy.equipment?.PrimaryEq?.PrimaryVerb;
                if (verb != null && !verb.verbProps.IsMeleeAttack && verb.verbProps.LaunchesProjectile)
                {
                    threat.Verb = verb;
                    threat.Range = verb.EffectiveRange;
                }

                if (ranged != null)
                {
                    threat.HasMyVerb = true;
                    threat.MyRange = ranged.EffectiveRange;
                    threat.MyMinRange = ranged.verbProps.EffectiveMinRange(enemy, me);
                }

                threats.Add(threat);
            }
        }

        private void CollectTurrets()
        {
            turrets.Clear();
            foreach (StructureInfo structure in targets.Structures)
            {
                if (!structure.Turret || structure.Relation == StructureRelation.Neutral || !(structure.Thing is Building_TurretGun turret)
                    || !StructureFamily.TurretCanFire(turret))
                {
                    continue;
                }

                Verb verb = turret.AttackVerb;
                turrets.Add(new TurretArc { Turret = turret, Relation = structure.Relation, Verb = verb, Range = verb.EffectiveRange });
            }
        }

        // The turret's attack verb can hit the cell from the turret (Verb.CanHitTargetFrom).
        private static bool InArc(TurretArc turret, IntVec3 cell) =>
            cell.DistanceTo(turret.Turret.Position) <= turret.Range && turret.Verb.CanHitTargetFrom(turret.Turret.Position, cell);

        private unsafe void BuildPool()
        {
            pool.Clear();
            int cells = map.cellIndices.NumGridCells;
            if (poolIndex.Length != cells)
            {
                poolIndex = new int[cells];
                for (int i = 0; i < cells; i++)
                {
                    poolIndex[i] = -1;
                }

                poolCellCount = 0;
            }
            else
            {
                for (int i = 0; i < poolCellCount; i++)
                {
                    poolIndex[poolCellIndices[i]] = -1;
                }

                poolCellCount = 0;
            }

            // Scan the travel flood's tight bounding box in natural z*sizeX + x order:
            // identical map-index order without Array.Sort or div/mod, reading grids via raw pointers.
            TravelFlood travel = ctx.Travel;
            int[] costsArr = travel.CostsRaw;
            if (!travel.HasReached || costsArr == null)
            {
                poolBuilt = true;
                return;
            }

            int sizeX = map.Size.x;
            int meX = me.Position.x;
            int meZ = me.Position.z;
            int nearRadiusSq = (int)(CandidateGenerators.Radius * CandidateGenerators.Radius);
            int minX = travel.ReachedMinX;
            int maxX = travel.ReachedMaxX;
            int minZ = travel.ReachedMinZ;
            int maxZ = travel.ReachedMaxZ;

            int* pNormal = (int*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(map.pathing.Normal.pathGrid.Grid_Unsafe);
            int* pFence = (int*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(map.pathing.FenceBlocked.pathGrid.Grid_Unsafe);
            ThingGrid thingGrid = map.thingGrid;

            fixed (int* pCosts = costsArr)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    int rowBase = cz * sizeX;
                    int dz = cz - meZ;
                    int dzSq = dz * dz;
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        int index = rowBase + cx;
                        int ticks = pCosts[index];
                        if (ticks < 0 || pNormal[index] >= 10000 || pFence[index] >= 10000)
                        {
                            continue;
                        }

                        var cell = new IntVec3(cx, 0, cz);
                        if (hasArea && !cell.InHorDistOf(areaCenter, areaRadius))
                        {
                            continue;
                        }

                        List<Thing> things = thingGrid.ThingsListAtFast(index);
                        int thingCount = things.Count;
                        bool standable = true;
                        Pawn occupant = null;
                        for (int t = 0; t < thingCount; t++)
                        {
                            Thing thing = things[t];
                            if (thing.def.passability != Traversability.Standable)
                            {
                                standable = false;
                                break;
                            }

                            if (occupant == null && thing is Pawn p)
                            {
                                occupant = p;
                            }
                        }

                        if (!standable || (occupant != null && occupant != me && !occupant.Downed))
                        {
                            continue;
                        }

                        int at = pool.Count;
                        if (poolCellCount == poolCellIndices.Length)
                        {
                            Array.Resize(ref poolCellIndices, poolCellIndices.Length * 2);
                        }

                        poolCellIndices[poolCellCount++] = index;
                        poolIndex[index] = at;
                        int dx = cx - meX;
                        var entry = new PoolCell { Cell = cell, Travel = ticks };
                        if (dx * dx + dzSq <= nearRadiusSq)
                        {
                            entry.Near = true;
                            entry.SeenBy = ViewOf(cell, at);
                            nearPoolIndices.Add(at);
                        }

                        pool.Add(entry);
                    }
                }
            }

            poolBuilt = true;
        }

        // The threats' lines to the cell and the cover they leave it, into the pool's cover slots
        // (at) or the scratch slots past the pool's end (-1); returns the threats that see it.
        private byte ViewOf(IntVec3 cell, int at)
        {
            int baseSlot = (at >= 0 ? at : pool.Count) * CandidateGenerators.Threats;
            if (poolCover.Length < baseSlot + CandidateGenerators.Threats * 2)
            {
                Array.Resize(ref poolCover, Math.Max(poolCover.Length * 2, baseSlot + CandidateGenerators.Threats * 2));
            }

            byte seenBy = 0;
            for (int k = 0; k < threats.Count; k++)
            {
                IntVec3 source = threats[k].Pawn.Position;
                if (sight.SeesFrom(source, cell))
                {
                    seenBy |= (byte)(1 << k);
                    poolCover[baseSlot + k] = sight.CoverFrom(source, cell);
                }
                else
                {
                    poolCover[baseSlot + k] = 1f;
                }
            }

            return seenBy;
        }

        // The structure entry of an edifice, or false when it is no relevant structure.
        private bool TryGetStructure(Thing thing, out StructureInfo structure)
        {
            if (structureIndex.TryGetValue(thing, out int index))
            {
                structure = targets.Structures[index];
                return true;
            }

            structure = default(StructureInfo);
            return false;
        }

        private int PoolOf(IntVec3 cell)
        {
            if (!poolBuilt || !cell.InBounds(map))
            {
                return -1;
            }

            return poolIndex[map.cellIndices.CellToIndex(cell)];
        }

        private bool Seen(int pool, int threat) => (this.pool[pool].SeenBy & (1 << threat)) != 0;

        private float CoverOf(int pool, int threat) => poolCover[pool * CandidateGenerators.Threats + threat];

        // Ranks the pool cells a generator's score accepts (rwsim Generation::rank).
        private void Rank(CandidateGenerator generator, bool nearOnly)
        {
            ranker.Clear();
            IntVec3 mePos = me.Position;
            if (nearOnly)
            {
                for (int n = 0; n < nearPoolIndices.Count; n++)
                {
                    int i = nearPoolIndices[n];
                    PoolCell cell = pool[i];
                    if (cell.Cell == mePos)
                    {
                        continue;
                    }

                    if (Score(generator, i, out float score))
                    {
                        ranker.Offer(score, cell.Travel, i);
                    }
                }
            }
            else
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    PoolCell cell = pool[i];
                    if (cell.Cell == mePos)
                    {
                        continue;
                    }

                    if (Score(generator, i, out float score))
                    {
                        ranker.Offer(score, cell.Travel, i);
                    }
                }
            }

            ranker.CopyTo(ranked[(int)generator]);
        }

        private bool Score(CandidateGenerator generator, int i, out float score)
        {
            switch (generator)
            {
                case CandidateGenerator.Cover: return CoverScore(i, out score);
                case CandidateGenerator.FiringLine: return FiringLineScore(i, out score);
                case CandidateGenerator.Peek: return PeekScore(i, out score);
                case CandidateGenerator.Kite: return KiteScore(i, out score);
                case CandidateGenerator.Support: return SupportScore(i, out score);
                case CandidateGenerator.Crossfire: return CrossfireScore(i, out score);
                case CandidateGenerator.Retreat: return RetreatScore(i, out score);
                case CandidateGenerator.Guard: return GuardScore(i, out score);
                case CandidateGenerator.Objective: return ObjectiveScore(i, out score);
                default: throw new ArgumentOutOfRangeException(nameof(generator), generator, null);
            }
        }

        // ---- Cover: the best cover from the threats; cover that still sees one ranks above hidden cells.

        private void Cover()
        {
            if (threats.Count > 0)
            {
                Rank(CandidateGenerator.Cover, true);
            }
        }

        private bool CoverScore(int i, out float score)
        {
            float total = 0f;
            for (int k = 0; k < threats.Count; k++)
            {
                total += CoverOf(i, k);
            }

            score = total / threats.Count + (pool[i].SeenBy != 0 ? 0.5f : 0f);
            return true;
        }

        // ---- FiringLine: cells a threat stands within range of and is seen from, best at the
        // weapon's most accurate distance where the threat has the least cover.

        private static readonly float[] AccuracyBands = { 3f, 12f, 25f, 40f };

        private float idealDistance;
        private float weaponRange;

        private void FiringLine()
        {
            if (ranged == null || threats.Count == 0)
            {
                return;
            }

            // The weapon summary's range and accuracy bands (VerbProperties accuracyTouch, Short,
            // Medium and Long hold at 3, 12, 25 and 40 cells); none for a main attack that does not shoot.
            weaponRange = myWeapon.Range;
            idealDistance = 3f;
            float best = -1f;
            for (int band = 0; band < AccuracyBands.Length; band++)
            {
                float accuracy = band == 0 ? myWeapon.AccuracyTouch : band == 1 ? myWeapon.AccuracyShort
                    : band == 2 ? myWeapon.AccuracyMedium : myWeapon.AccuracyLong;
                if (AccuracyBands[band] <= weaponRange + 3f && accuracy > best)
                {
                    best = accuracy;
                    idealDistance = Mathf.Min(AccuracyBands[band], weaponRange);
                }
            }

            Rank(CandidateGenerator.FiringLine, true);
        }

        private bool FiringLineScore(int i, out float score)
        {
            score = 0f;
            bool any = false;
            IntVec3 cell = pool[i].Cell;
            for (int k = 0; k < threats.Count; k++)
            {
                Threat threat = threats[k];
                if (!Seen(i, k) || !threat.HasMyVerb)
                {
                    continue;
                }

                float distance = cell.DistanceTo(threat.Pawn.Position);
                if (distance > threat.MyRange || distance < threat.MyMinRange)
                {
                    continue;
                }

                float block = threat.Pawn.def.CanBenefitFromCover
                    ? sight.CoverFrom(cell, threat.Pawn.Position)
                    : 0f;
                float value = (1f - Mathf.Abs(distance - idealDistance) / Mathf.Max(weaponRange, 1f)) * (1f - block);
                if (!any || value > score)
                {
                    score = value;
                    any = true;
                }
            }

            return any;
        }

        // ---- Peek: cells no threat sees, a step from a cell that sees one, or behind a door the
        // pawn opens.

        private void Peek()
        {
            if (threats.Count > 0)
            {
                Rank(CandidateGenerator.Peek, true);
            }
        }

        private bool PeekScore(int i, out float score)
        {
            score = 0f;
            if (pool[i].SeenBy != 0)
            {
                return false;
            }

            float best = -1f;
            IntVec3 cell = pool[i].Cell;
            for (int a = 0; a < 8; a++)
            {
                IntVec3 step = cell + GenAdj.AdjacentCells[a];
                if (!step.InBounds(map))
                {
                    continue;
                }

                int sees = 0;
                bool throughDoor = false;
                Building_Door door = step.GetDoor(map);
                if (door != null)
                {
                    if (!door.PawnCanOpen(me))
                    {
                        continue;
                    }

                    // Standing in the doorway opens the door: the line starts past it.
                    foreach (Threat threat in threats)
                    {
                        if (GenSight.LineOfSight(step, threat.Pawn.Position, map, skipFirstCell: true))
                        {
                            sees++;
                        }
                    }

                    throughDoor = true;
                }
                else
                {
                    int stepPool = PoolOf(step);
                    if (stepPool >= 0 && pool[stepPool].Near)
                    {
                        for (int k = 0; k < threats.Count; k++)
                        {
                            sees += Seen(stepPool, k) ? 1 : 0;
                        }
                    }
                }

                if (sees > 0)
                {
                    best = Mathf.Max(best, sees + (throughDoor ? 0.5f : 0f));
                }
            }

            if (best < 0f)
            {
                return false;
            }

            score = best;
            return true;
        }

        // ---- Kite: inside the pawn's range of the nearest threat and outside the threat's.

        private void Kite()
        {
            if (ranged != null && threats.Count > 0 && threats[0].HasMyVerb)
            {
                Rank(CandidateGenerator.Kite, true);
            }
        }

        private bool KiteScore(int i, out float score)
        {
            score = 0f;
            Threat threat = threats[0];
            if (!Seen(i, 0))
            {
                return false;
            }

            float distance = pool[i].Cell.DistanceTo(threat.Pawn.Position);
            if (distance > threat.MyRange || distance < threat.MyMinRange)
            {
                return false;
            }

            score = (distance > threat.Range ? 1f : 0f) + distance / threat.MyRange;
            return true;
        }

        // ---- Support: behind a teammate fighting a threat in melee, where the pawn's shots cannot hit it.

        private void Support()
        {
            if (ranged == null)
            {
                return;
            }

            fights.Clear();
            foreach (Pawn ally in ctx.Teammates)
            {
                if (ally.Downed)
                {
                    continue;
                }

                if (PawnReader.MainAttackShoots(ally) && ally.CurJobDef != JobDefOf.AttackMelee)
                {
                    continue;
                }

                Pawn enemy = null;
                if (PawnReader.AimTarget(ally) is Pawn aimed && ctx.Enemies.Contains(aimed))
                {
                    enemy = aimed;
                }

                if (enemy == null)
                {
                    foreach (Pawn candidate in ctx.Enemies)
                    {
                        if (!candidate.Downed && candidate.Position.AdjacentTo8WayOrInside(ally.Position))
                        {
                            enemy = candidate;
                            break;
                        }
                    }
                }

                if (enemy != null && !enemy.Downed)
                {
                    fights.Add(new MeleeFight { Ally = ally, Enemy = enemy });
                }
            }

            if (fights.Count > 0)
            {
                Rank(CandidateGenerator.Support, true);
            }
        }

        private bool SupportScore(int i, out float score)
        {
            score = 0f;
            IntVec3 cell = pool[i].Cell;
            foreach (MeleeFight fight in fights)
            {
                IntVec3 enemy = fight.Enemy.Position;
                if (VerbUtility.InterceptChanceFactorFromDistance(cell.ToVector3Shifted(), fight.Ally.Position) != 0f)
                {
                    continue;
                }

                if (cell.DistanceToSquared(enemy) <= fight.Ally.Position.DistanceToSquared(enemy))
                {
                    continue;
                }

                if (cell.DistanceTo(enemy) > ranged.EffectiveRange || !sight.SeesFrom(enemy, cell))
                {
                    continue;
                }

                score = 1f;
                return true;
            }

            return false;
        }

        // ---- Crossfire: cells that see the enemy most teammates aim at, at the widest angle from
        // their firing lines (the pawn's own line when no teammate aims).

        private void Crossfire()
        {
            Thing[] mateAims = currentBuilder.TeammateAims;
            int mateCount = ctx.Teammates.Count < mateAims.Length ? ctx.Teammates.Count : mateAims.Length;
            int bestCount = 0;
            for (int e = 0; e < ctx.Enemies.Count; e++)
            {
                Pawn enemy = ctx.Enemies[e];
                if (enemy.Downed)
                {
                    continue;
                }

                int count = 0;
                for (int m = 0; m < mateCount; m++)
                {
                    if (mateAims[m] == enemy)
                    {
                        count++;
                    }
                }

                if (count > bestCount)
                {
                    bestCount = count;
                    crossfireTarget = enemy;
                }
            }

            if (crossfireTarget != null)
            {
                for (int m = 0; m < mateCount; m++)
                {
                    if (mateAims[m] == crossfireTarget)
                    {
                        crossfireRefs.Add(ctx.Teammates[m].Position);
                    }
                }
            }
            else if (threats.Count > 0)
            {
                crossfireTarget = threats[0].Pawn;
                crossfireRefs.Add(me.Position);
            }

            if (crossfireTarget == null)
            {
                return;
            }

            crossfireReach = CandidateGenerators.Radius;
            crossfireMinReach = 0f;
            if (ranged != null)
            {
                // The verb's ranges against this target: an adjacent standing hostile is inside a
                // projectile verb's minimum range.
                crossfireReach = ranged.EffectiveRange;
                crossfireMinReach = ranged.verbProps.EffectiveMinRange(crossfireTarget, me);
            }

            Rank(CandidateGenerator.Crossfire, true);
        }

        private bool CrossfireScore(int i, out float score)
        {
            score = 0f;
            IntVec3 cell = pool[i].Cell;
            IntVec3 target = crossfireTarget.Position;
            float distance = cell.DistanceTo(target);
            if (distance > crossfireReach || distance < crossfireMinReach || !sight.SeesFrom(target, cell))
            {
                return false;
            }

            score = SmallestAngle(cell, target);
            return true;
        }

        private float SmallestAngle(IntVec3 cell, IntVec3 target)
        {
            float angle = FlatAngle(cell - target);
            float smallest = 180f;
            foreach (IntVec3 reference in crossfireRefs)
            {
                float delta = Mathf.Abs(angle - FlatAngle(reference - target));
                if (delta > 180f)
                {
                    delta = 360f - delta;
                }

                smallest = Mathf.Min(smallest, delta);
            }

            return smallest;
        }

        // Matches rwsim Cell::angle_flat() directly via Atan2 rather than Unity's
        // Quaternion.LookRotation Euler extraction, avoiding ~1e-5 asymmetry on ties.
        private static float FlatAngle(IntVec3 delta)
        {
            if (delta.x == 0 && delta.z == 0)
            {
                return 0f;
            }

            float angle = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            return angle < 0f ? angle + 360f : angle;
        }

        // ---- Breach: beside a hostile door or a path-blocking structure, a hostile turret's blind
        // spots, and a friendly turret's arc.

        private void Breach()
        {
            foreach (List<ScoredPool> kind in breachKinds)
            {
                kind.Clear();
            }

            IntVec3 mePos = me.Position;
            for (int n = 0; n < nearPoolIndices.Count; n++)
            {
                int i = nearPoolIndices[n];
                PoolCell cell = pool[i];
                if (cell.Cell == mePos)
                {
                    continue;
                }

                for (int d = 0; d < 4; d++)
                {
                    IntVec3 step = cell.Cell + GenAdj.CardinalDirections[d];
                    if (!step.InBounds(map))
                    {
                        continue;
                    }

                    Building edifice = step.GetEdifice(map);
                    if (edifice == null || !TryGetStructure(edifice, out StructureInfo structure))
                    {
                        continue;
                    }

                    if (structure.PathBlocker || (structure.Door && structure.Relation == StructureRelation.Hostile))
                    {
                        breachKinds[0].Add(new ScoredPool(-cell.Travel, i));
                        break;
                    }
                }

                foreach (TurretArc turret in turrets)
                {
                    float distance = cell.Cell.DistanceTo(turret.Turret.Position);
                    if (distance > turret.Range + 2f)
                    {
                        continue;
                    }

                    bool inArc = InArc(turret, cell.Cell);
                    if (turret.Relation == StructureRelation.Hostile)
                    {
                        if (!inArc)
                        {
                            breachKinds[1].Add(new ScoredPool(-distance, i));
                        }
                    }
                    else if (inArc)
                    {
                        breachKinds[2].Add(new ScoredPool((cell.SeenBy != 0 ? 1f : 0f) - distance * 0.01f, i));
                    }
                }
            }

            CandidateSelection.BreachRoundRobin(breachKinds, ranked[(int)CandidateGenerator.Breach]);
        }

        // ---- Retreat: farther from the threats than the pawn stands, hidden from them first.

        private float retreatHere;

        private void Retreat()
        {
            if (threats.Count == 0)
            {
                return;
            }

            retreatHere = NearestThreat(me.Position);
            Rank(CandidateGenerator.Retreat, true);
        }

        private float NearestThreat(IntVec3 cell)
        {
            float nearest = 1e9f;
            foreach (Threat threat in threats)
            {
                nearest = Mathf.Min(nearest, cell.DistanceTo(threat.Pawn.Position));
            }

            return nearest;
        }

        private bool RetreatScore(int i, out float score)
        {
            score = 0f;
            PoolCell cell = pool[i];
            float away = NearestThreat(cell.Cell);
            if (away <= retreatHere)
            {
                return false;
            }

            score = away + (cell.SeenBy == 0 ? 4f : 0f) - cell.Travel * 0.002f;
            return true;
        }

        // ---- Guard: beside a VIP or objective-carrying teammate (none in the game: every VIP
        // value and carrying flag is 0), else beside a downed teammate, toward the nearest threat.

        private readonly List<Pawn> guarded = new List<Pawn>();

        private void Guard()
        {
            guarded.Clear();
            foreach (Pawn ally in ctx.Teammates)
            {
                if (ally.Downed)
                {
                    guarded.Add(ally);
                }
            }

            if (guarded.Count > 0)
            {
                Rank(CandidateGenerator.Guard, true);
            }
        }

        private bool GuardScore(int i, out float score)
        {
            score = 0f;
            PoolCell cell = pool[i];
            foreach (Pawn ally in guarded)
            {
                if (!cell.Cell.InHorDistOf(ally.Position, 2f))
                {
                    continue;
                }

                float toward = threats.Count > 0 ? -cell.Cell.DistanceTo(threats[0].Pawn.Position) : 0f;
                score = toward - cell.Travel * 0.001f;
                return true;
            }

            return false;
        }

        // ---- Objective: the reached cell nearest the team's objective, and the one about half as far along.

        private float objectiveHere;
        private int objectiveHereSq;
        private bool singleObjective;
        private IntVec3 soleObjective;

        private void Objective()
        {
            if (ctx.Objectives.Count == 0)
            {
                return;
            }

            singleObjective = ctx.Objectives.Count == 1;
            if (singleObjective)
            {
                soleObjective = ctx.Objectives[0];
                objectiveHereSq = (me.Position - soleObjective).LengthHorizontalSquared;
                objectiveHere = Mathf.Sqrt(objectiveHereSq);
            }
            else
            {
                objectiveHere = ObjectiveDistanceOf(me.Position);
            }

            Rank(CandidateGenerator.Objective, false);
            List<int> list = ranked[(int)CandidateGenerator.Objective];
            if (list.Count == 0)
            {
                return;
            }

            IntVec3 best = pool[list[0]].Cell;
            var middle = new IntVec3((me.Position.x + best.x) / 2, 0, (me.Position.z + best.z) / 2);
            int half = -1;
            int halfDistance = 0;
            IntVec3 mePos = me.Position;
            for (int i = 0; i < pool.Count; i++)
            {
                IntVec3 cell = pool[i].Cell;
                if (cell == mePos || cell == best)
                {
                    continue;
                }

                if (singleObjective)
                {
                    if ((cell - soleObjective).LengthHorizontalSquared >= objectiveHereSq)
                    {
                        continue;
                    }
                }
                else if (ObjectiveDistanceOf(cell) >= objectiveHere)
                {
                    continue;
                }

                int distance = cell.DistanceToSquared(middle);
                if (half < 0 || distance < halfDistance)
                {
                    half = i;
                    halfDistance = distance;
                }
            }

            if (half >= 0)
            {
                list.Remove(half);
                list.Insert(1, half);
            }
        }

        private float ObjectiveDistanceOf(IntVec3 cell)
        {
            float nearest = 1e9f;
            for (int i = 0; i < ctx.Objectives.Count; i++)
            {
                nearest = Mathf.Min(nearest, cell.DistanceTo(ctx.Objectives[i]));
            }

            return nearest;
        }

        private bool ObjectiveScore(int i, out float score)
        {
            IntVec3 cell = pool[i].Cell;
            if (singleObjective)
            {
                int dx = cell.x - soleObjective.x;
                int dz = cell.z - soleObjective.z;
                int distSq = dx * dx + dz * dz;
                if (distSq >= objectiveHereSq)
                {
                    score = 0f;
                    return false;
                }

                // Strictly order-preserving with -sqrt(distSq) for RankedCells (exact float for distSq <= 2^24).
                score = -distSq;
                return true;
            }

            float distance = ObjectiveDistanceOf(cell);
            score = -distance;
            return distance < objectiveHere;
        }

        // ---- Random: reachable cells drawn uniformly. The sim draws from its own seeded stream
        // (rng_purpose kEnvRandomCandidates); the game's draws come from the game's Rand, seeded
        // by the tick and the pawn so a decision repeats, and cannot equal the sim's cells.

        private void Random()
        {
            List<int> list = ranked[(int)CandidateGenerator.Random];
            if (pool.Count <= 1)
            {
                return;
            }

            Rand.PushState(Gen.HashCombineInt(Find.TickManager.TicksGame, me.thingIDNumber));
            try
            {
                for (int draw = 0; draw < CandidateGenerators.RankedPerGenerator; draw++)
                {
                    int index = Rand.Range(0, pool.Count);
                    if (pool[index].Cell == me.Position)
                    {
                        continue;
                    }

                    if (!list.Contains(index))
                    {
                        list.Add(index);
                        currentFrame?.RandomCandidates.Add(pool[index].Cell);
                    }
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        // ---- The row's features (rwsim Generation::features).

        private CandidateValues Features(IntVec3 cell)
        {
            CandidateValues v = CandidateValues.Empty;
            v.Dx = cell.x - me.Position.x;
            v.Dz = cell.z - me.Position.z;
            v.TravelTicks = Math.Max(ctx.TravelTicks(cell), 0);

            if (threats.Count > 0)
            {
                int at = PoolOf(cell);
                if (at < 0 || !pool[at].Near)
                {
                    ViewOf(cell, -1);
                    at = pool.Count;
                }

                float total = 0f;
                for (int k = 0; k < threats.Count; k++)
                {
                    total += poolCover[at * CandidateGenerators.Threats + k];
                }

                v.Cover = total / threats.Count;
            }

            foreach (Pawn enemy in standing)
            {
                if (sight.SeesFrom(enemy.Position, cell))
                {
                    v.EnemyLos++;
                }

                float distance = cell.DistanceTo(enemy.Position);
                if (v.NearestEnemyDistance < 0f || distance < v.NearestEnemyDistance)
                {
                    v.NearestEnemyDistance = distance;
                }
            }

            bool useWeaponAcc = !currentBuilder.UsesCombatExtended;
            ref PawnSnapshot selfSnap = ref currentBuilder.PawnCache.Get(me, currentBuilder, isSelf: true);
            for (int k = 0; k < threats.Count; k++)
            {
                Threat threat = threats[k];
                float distance = cell.DistanceTo(threat.Pawn.Position);
                if (threat.HasMyVerb
                    && CellShots.TryHitChance(ref selfSnap.ShotProfile, me, ranged, cell, threat.Pawn, threat.Pawn.Position,
                        myWeapon, useWeaponAcc, sight, out float mine))
                {
                    v.MyHitChance = Mathf.Max(v.MyHitChance, mine);
                    if (distance > threat.Range)
                    {
                        v.RangeAdvantage = true;
                    }
                }

                if (threat.Verb != null
                    && CellShots.TryHitChance(ref threatShotProfiles[k], threat.Pawn, threat.Verb, threat.Pawn.Position,
                        me, cell, default, false, sight, out float theirs))
                {
                    v.TheirHitChance = Mathf.Max(v.TheirHitChance, theirs);
                }
            }

            if (crossfireTarget != null && crossfireRefs.Count > 0)
            {
                v.CrossfireAngle = SmallestAngle(cell, crossfireTarget.Position);
            }

            foreach (MeleeFight fight in fights)
            {
                IntVec3 enemy = fight.Enemy.Position;
                if (VerbUtility.InterceptChanceFactorFromDistance(cell.ToVector3Shifted(), fight.Ally.Position) == 0f
                    && cell.DistanceToSquared(enemy) > fight.Ally.Position.DistanceToSquared(enemy))
                {
                    v.FriendlyFireFree = true;
                }
            }

            foreach (TurretArc turret in turrets)
            {
                if (!InArc(turret, cell))
                {
                    continue;
                }

                if (turret.Relation == StructureRelation.Friendly)
                {
                    v.InFriendlyTurretArc = true;
                }

                if (turret.Relation == StructureRelation.Hostile)
                {
                    v.InHostileTurretArc = true;
                }
            }

            for (int d = 0; d < 4; d++)
            {
                IntVec3 step = cell + GenAdj.CardinalDirections[d];
                if (!step.InBounds(map))
                {
                    continue;
                }

                Building edifice = step.GetEdifice(map);
                if (edifice == null)
                {
                    continue;
                }

                if (edifice is Building_Door)
                {
                    StructureRelation relation = Targets.RelationOf(ctx, edifice);
                    if (relation == StructureRelation.Friendly)
                    {
                        v.AdjacentToFriendlyDoor = true;
                    }

                    if (relation == StructureRelation.Hostile)
                    {
                        v.AdjacentToHostileDoor = true;
                        v.AdjacentToBreach = true;
                    }
                }

                if (TryGetStructure(edifice, out StructureInfo structure) && structure.PathBlocker)
                {
                    v.AdjacentToBreach = true;
                }
            }

            foreach (Pawn ally in ctx.Teammates)
            {
                float distance = cell.DistanceTo(ally.Position);
                if (v.NearestTeammateDistance < 0f || distance < v.NearestTeammateDistance)
                {
                    v.NearestTeammateDistance = distance;
                }

                if (ctx.Tier.SeeIntents && BrainControl.IsControlled(ally))
                {
                    BrainIntent intent = BrainControl.Intent(ally);
                    if (intent.Kind == IntentKind.Move && intent.Target.IsValid && intent.Target.Cell == cell)
                    {
                        v.Reserved = true;
                    }
                }
            }

            foreach (IntVec3 objective in ctx.Objectives)
            {
                float distance = cell.DistanceTo(objective);
                if (v.ObjectiveDistance < 0f || distance < v.ObjectiveDistance)
                {
                    v.ObjectiveDistance = distance;
                }
            }

            if (!v.Reserved && IsActivelyReservedByOther(map.pawnDestinationReservationManager, cell, me))
            {
                v.Reserved = true;
            }

            // Read via AvoidGrid.Grid (not the indexer) so RimWorld regenerates a dirty grid
            // immediately after turrets or walls are spawned or destroyed.
            v.AvoidWeight = map.avoidGrid.Grid[map.cellIndices.CellToIndex(cell)];
            return v;
        }

        private void CollectActiveReservations()
        {
            activeReservedCells.Clear();
            PawnDestinationReservationManager mgr = map.pawnDestinationReservationManager;
            for (int i = 0; i < ctx.Teammates.Count; i++)
            {
                Pawn mate = ctx.Teammates[i];
                PawnDestinationReservationManager.PawnDestinationReservation res = mgr.MostRecentReservationFor(mate);
                if (res != null && !res.obsolete && res.job == mate.CurJob)
                {
                    activeReservedCells.Add(res.target);
                }
            }

            for (int i = 0; i < ctx.Enemies.Count; i++)
            {
                Pawn enemy = ctx.Enemies[i];
                PawnDestinationReservationManager.PawnDestinationReservation res = mgr.MostRecentReservationFor(enemy);
                if (res != null && !res.obsolete && res.job == enemy.CurJob)
                {
                    activeReservedCells.Add(res.target);
                }
            }
        }

        // Matches rwsim's PawnDestinationReservationManager (which releases claims on StopDead):
        // RimWorld's IsReserved() also returns obsolete claims left after a pawn ended Goto, so
        // ignore obsolete reservations and check active claims of combat participants.
        private bool IsActivelyReservedByOther(PawnDestinationReservationManager mgr, IntVec3 cell, Pawn me)
        {
            if (activeReservedCells.Contains(cell))
            {
                return true;
            }

            if (mgr.IsReserved(cell, out Pawn claimant) && claimant != null && claimant != me)
            {
                PawnDestinationReservationManager.PawnDestinationReservation recent = mgr.MostRecentReservationFor(claimant);
                if (recent != null && !recent.obsolete && recent.job == claimant.CurJob && recent.target == cell)
                {
                    return true;
                }
            }

            return false;
        }

        private struct PoolCell
        {
            public IntVec3 Cell;
            public int Travel;
            public bool Near;
            public byte SeenBy;
        }

        private struct Threat
        {
            public Pawn Pawn;

            // The threat's primary ranged verb and its reach: the verb's range, else melee reach.
            public Verb Verb;
            public float Range;

            // The pawn's primary ranged verb against the threat: its range and the minimum range it has at this target.
            public bool HasMyVerb;
            public float MyRange;
            public float MyMinRange;
        }

        private struct MeleeFight
        {
            public Pawn Ally;
            public Pawn Enemy;
        }

        private struct TurretArc
        {
            public Building_TurretGun Turret;
            public StructureRelation Relation;
            public Verb Verb;
            public float Range;
        }
    }
}

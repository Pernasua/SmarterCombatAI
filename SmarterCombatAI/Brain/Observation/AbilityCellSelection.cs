using System;
using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    /// <summary>
    /// The generators of ability cells, the cells a Use ability may target (rwsim
    /// env/ability_cells.hpp AbilityCellGenerator): schema v2's generators field holds the first
    /// ten, v4's generators_v4 field the rest.
    /// </summary>
    public enum AbilityCellGenerator : byte
    {
        Self,
        Enemy,
        BesideEnemy,
        Cluster,
        FireLine,
        BesideAlly,
        Choke,
        Flank,
        BeyondWall,
        Candidate,
        Weapon,
        Mannable,
        Gear,
    }

    /// <summary>The ability cell generators' constants and labels (rwsim ability_cells.hpp and observation.cpp).</summary>
    public static class AbilityCellGenerators
    {
        public const int Count = 13;

        /// <summary>The generators schema v2's generators field shows; v4's generators_v4 shows the rest.</summary>
        public const int V2Count = 10;

        /// <summary>Ranked cells kept per generator, and the rounds of the selection (kRankedPerGenerator).</summary>
        public const int RankedPerGenerator = 6;

        /// <summary>The labels of schema v2's generators field.</summary>
        public static readonly string[] V2Labels =
        {
            "self", "enemy", "beside_enemy", "cluster", "fire_line", "beside_ally", "choke", "flank", "beyond_wall", "candidate",
        };

        /// <summary>The labels of schema v4's generators_v4 field.</summary>
        public static readonly string[] V4Labels = { "weapon" };

        public static ushort Bit(AbilityCellGenerator generator) => (ushort)(1u << (int)generator);
    }

    /// <summary>
    /// What a pawn's usables ask of the ability cells (rwsim ability_cells.hpp AbilityCellNeeds and
    /// add_ability_cell_needs): the generators to run, the largest effect radius of its area usables
    /// (the cluster generator and each cell's counts) and the largest range of its jump usables
    /// (beyond_wall).
    /// </summary>
    public struct AbilityCellNeeds
    {
        public ushort Generators;
        public float AreaRadius;
        public float JumpRange;
        public bool TurretTargets;

        public bool Wants(AbilityCellGenerator generator) => (Generators & AbilityCellGenerators.Bit(generator)) != 0;

        /// <summary>
        /// Adds one usable's needs: a usable whose target mode is cell or dual_pawn_to_cell (the
        /// caller asks only of those). A pick-up asks for the weapon cells alone, a ManTurret order
        /// for mannable emplacements alone, a wear or outfit swap for the gear cells alone, a carry for the Move candidates, another dual-target
        /// usable for cells beside allies and enemies and the candidates; the rest by their effect
        /// families, as add_ability_cell_needs does.
        /// </summary>
        public void Add(ushort effects, float effectRadius, float range, bool dual, bool pickup,
            bool isManTurret = false, bool isTargetTurret = false, bool isGear = false)
        {
            if (pickup)
            {
                Want(AbilityCellGenerator.Weapon);
                return;
            }

            if (isManTurret)
            {
                Want(AbilityCellGenerator.Mannable);
                return;
            }

            if (isGear)
            {
                Want(AbilityCellGenerator.Gear);
                return;
            }

            if (isTargetTurret)
            {
                TurretTargets = true;
            }

            if (Has(effects, EffectFamily.CarryDowned))
            {
                Want(AbilityCellGenerator.Candidate);
                return;
            }

            if (dual)
            {
                Want(AbilityCellGenerator.BesideAlly);
                Want(AbilityCellGenerator.BesideEnemy);
                Want(AbilityCellGenerator.Candidate);
                return;
            }

            bool known = false;
            if (Has(effects, EffectFamily.Damage) || Has(effects, EffectFamily.Stun) || Has(effects, EffectFamily.Debuff)
                || Has(effects, EffectFamily.Berserk))
            {
                Want(AbilityCellGenerator.Enemy);
                if (effectRadius > 0f)
                {
                    Want(AbilityCellGenerator.Cluster);
                }

                known = true;
            }

            if (Has(effects, EffectFamily.Smoke))
            {
                Want(AbilityCellGenerator.Self);
                Want(AbilityCellGenerator.FireLine);
                Want(AbilityCellGenerator.Enemy);
                known = true;
            }

            if (Has(effects, EffectFamily.Wallraise))
            {
                Want(AbilityCellGenerator.Choke);
                Want(AbilityCellGenerator.FireLine);
                known = true;
            }

            if (Has(effects, EffectFamily.TeleportOrJump))
            {
                Want(AbilityCellGenerator.BeyondWall);
                Want(AbilityCellGenerator.Candidate);
                Want(AbilityCellGenerator.BesideEnemy);
                JumpRange = Math.Max(JumpRange, range);
                known = true;
            }

            if (Has(effects, EffectFamily.SpawnTurret))
            {
                Want(AbilityCellGenerator.Flank);
                Want(AbilityCellGenerator.Candidate);
                known = true;
            }

            if (Has(effects, EffectFamily.ShieldBubble) || Has(effects, EffectFamily.Buff) || Has(effects, EffectFamily.Invisibility)
                || Has(effects, EffectFamily.Firefoam))
            {
                Want(AbilityCellGenerator.Self);
                Want(AbilityCellGenerator.BesideAlly);
                known = true;
            }

            if (!known)
            {
                Want(AbilityCellGenerator.Self);
                Want(AbilityCellGenerator.Enemy);
            }

            AreaRadius = Math.Max(AreaRadius, effectRadius);
        }

        private static bool Has(ushort effects, EffectFamily family) => (effects & EffectFamilies.Bit(family)) != 0;

        private void Want(AbilityCellGenerator generator) => Generators |= AbilityCellGenerators.Bit(generator);
    }

    /// <summary>One ability cell row as the selection gives it: the cell's key and its generators.</summary>
    public struct AbilityCellPick
    {
        /// <summary>The caller's key of the cell (the game side's map cell index).</summary>
        public int Cell;

        /// <summary>The generator whose proposal made the row.</summary>
        public AbilityCellGenerator Generator;

        /// <summary>Every generator that proposed the cell (<see cref="AbilityCellGenerators.Bit"/>).</summary>
        public ushort Generators;
    }

    /// <summary>
    /// The generators' proposals and the ability cell rows they make (rwsim ability_cells.cpp
    /// CellGeneration::add and run): each generator keeps its first
    /// <see cref="AbilityCellGenerators.RankedPerGenerator"/> distinct cells; the rows take each
    /// generator's best cell in generator order, then each one's second, and so on, up to the
    /// family's rows; a cell already a row gains the generator's bit, and once the rows are chosen a
    /// row also gains the bit of every generator whose list holds its cell deeper down. Reused.
    /// </summary>
    public sealed class AbilityCellLists
    {
        private readonly List<int>[] lists = new List<int>[AbilityCellGenerators.Count];

        public AbilityCellLists()
        {
            for (int g = 0; g < lists.Length; g++)
            {
                lists[g] = new List<int>(AbilityCellGenerators.RankedPerGenerator);
            }
        }

        public void Clear()
        {
            foreach (List<int> list in lists)
            {
                list.Clear();
            }
        }

        /// <summary>The cells the generator proposed, best first.</summary>
        public IReadOnlyList<int> Of(AbilityCellGenerator generator) => lists[(int)generator];

        /// <summary>Proposes a cell (a cell on the map: the caller checks the bounds); a repeat or a seventh cell is dropped.</summary>
        public void Add(AbilityCellGenerator generator, int cell)
        {
            List<int> list = lists[(int)generator];
            if (list.Count < AbilityCellGenerators.RankedPerGenerator && !list.Contains(cell))
            {
                list.Add(cell);
            }
        }

        /// <summary>The rows: at most <paramref name="maxRows"/>, in the round robin's order.</summary>
        public void Select(int maxRows, List<AbilityCellPick> rows)
        {
            rows.Clear();
            for (int depth = 0; depth < AbilityCellGenerators.RankedPerGenerator && rows.Count < maxRows; depth++)
            {
                for (int g = 0; g < AbilityCellGenerators.Count && rows.Count < maxRows; g++)
                {
                    List<int> list = lists[g];
                    if (depth >= list.Count)
                    {
                        continue;
                    }

                    int cell = list[depth];
                    var generator = (AbilityCellGenerator)g;
                    int taken = RowOf(rows, cell);
                    if (taken >= 0)
                    {
                        AbilityCellPick row = rows[taken];
                        row.Generators |= AbilityCellGenerators.Bit(generator);
                        rows[taken] = row;
                        continue;
                    }

                    rows.Add(new AbilityCellPick { Cell = cell, Generator = generator, Generators = AbilityCellGenerators.Bit(generator) });
                }
            }

            for (int r = 0; r < rows.Count; r++)
            {
                AbilityCellPick row = rows[r];
                for (int g = 0; g < AbilityCellGenerators.Count; g++)
                {
                    if (lists[g].Contains(row.Cell))
                    {
                        row.Generators |= AbilityCellGenerators.Bit((AbilityCellGenerator)g);
                    }
                }

                rows[r] = row;
            }
        }

        private static int RowOf(List<AbilityCellPick> rows, int cell)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Cell == cell)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}

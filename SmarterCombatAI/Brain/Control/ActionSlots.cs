using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Control
{
    /// <summary>One observation row an action points at: its schema family and its row in that family.</summary>
    public struct SlotRef
    {
        public string Family;
        public int Row;

        public SlotRef(string family, int row)
        {
            Family = family;
            Row = row;
        }

        public override string ToString() => Family + "[" + Row + "]";
    }

    /// <summary>
    /// What an action's arguments point at, read from the schema's <see cref="ActionLayout"/>
    /// (docs/formats.md "actions"): a Move's candidate row, an Attack option's target slot and verb
    /// slot, a Use ability's first target and destination. The observation's slot maps then give
    /// the game object of each row.
    /// </summary>
    public static class ActionSlots
    {
        public static bool TryMove(ActionLayout layout, int argument, out SlotRef cell)
        {
            cell = new SlotRef(layout.MoveFamily, argument);
            return argument >= 0 && argument < layout.MoveSize;
        }

        /// <summary>An attack option is target_slot * verb slot count + verb_slot.</summary>
        public static bool TryAttack(ActionLayout layout, int option, out SlotRef target, out string verbSlot)
        {
            target = default(SlotRef);
            verbSlot = null;
            int verbs = layout.VerbSlots.Count;
            if (option < 0 || option >= layout.AttackSize || verbs == 0)
            {
                return false;
            }

            verbSlot = layout.VerbSlots[option % verbs];
            return TryRange(layout.AttackTargetSlots, option / verbs, out target);
        }

        /// <summary>A Use ability's first target slot (self, a teammate row, an enemy row or an ability cell row).</summary>
        public static bool TryUseTarget(ActionLayout layout, int slot, out SlotRef target)
        {
            target = default(SlotRef);
            return slot >= 0 && slot < layout.AbilityTarget1Size && TryRange(layout.AbilityTarget1Slots, slot, out target);
        }

        /// <summary>A Use ability's destination: an ability cell row.</summary>
        public static bool TryUseDestination(ActionLayout layout, int destination, out SlotRef cell)
        {
            cell = new SlotRef(layout.AbilityTarget2Family, destination);
            return destination >= 0 && destination < layout.AbilityTarget2Size;
        }

        private static bool TryRange(IReadOnlyList<TargetSlotRange> ranges, int slot, out SlotRef target)
        {
            foreach (TargetSlotRange range in ranges)
            {
                if (slot >= range.FirstSlot && slot < range.FirstSlot + range.Rows)
                {
                    target = new SlotRef(range.Family, slot - range.FirstSlot);
                    return true;
                }
            }

            target = default(SlotRef);
            return false;
        }
    }
}

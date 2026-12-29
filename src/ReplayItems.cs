using System;
using EFT;

namespace RaidReplay
{
    internal static class ReplayItems
    {
        // Only visit freshly decoded replay descriptors. Keep the root, original
        // slot numbers and grid addresses. Dropping a container drops its subtree.
        internal static int Filter(ItemDescriptor root, Predicate<ItemDescriptor> available)
        {
            int removed = 0;
            bool Keep(ItemDescriptor child, int depth)
            {
                if (child == null || depth > 32 || !available(child))
                {
                    removed++;
                    return false;
                }
                Visit(child, depth);
                return true;
            }

            void Visit(ItemDescriptor item, int depth)
            {
                var slots = item.Slots;
                if (slots != null)
                    for (int i = slots.Count - 1; i >= 0; --i)
                        if (!Keep(slots[i].ContainedItem, depth + 1)) slots.RemoveAt(i);

                var grids = item.Grids;
                if (grids != null)
                    foreach (var grid in grids)
                    {
                        var cells = grid.ContainedItems;
                        if (cells == null) continue;
                        for (int i = cells.Count - 1; i >= 0; --i)
                            if (!Keep(cells[i].Item, depth + 1)) cells.RemoveAt(i);
                    }

                var stacks = item.StackSlots;
                if (stacks != null)
                    foreach (var stack in stacks)
                    {
                        var contents = stack.ContainedItems;
                        if (contents == null) continue;
                        for (int i = contents.Count - 1; i >= 0; --i)
                            if (!Keep(contents[i], depth + 1)) contents.RemoveAt(i);
                    }
            }
            Visit(root, 0);
            return removed;
        }
    }
}

using System;
using System.Collections.Generic;
using EFT;

// Stand-ins for the IL2CPP containers. The actual filter is compiled unchanged.
namespace EFT
{
    internal sealed class ItemDescriptor(string template)
    {
        public readonly string TemplateId = template;
        public List<(byte SlotNumber, ItemDescriptor ContainedItem)> Slots;
        public List<Grid> Grids;
        public List<StackSlot> StackSlots;
    }
    internal sealed record Grid(List<GridItem> ContainedItems);
    internal sealed record GridItem(ItemDescriptor Item, int X);
    internal sealed record StackSlot(List<ItemDescriptor> ContainedItems);
}

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static void ReplayItemChecks()
        {
            // Holster, scabbard, headwear and rig. Slot numbers are serialized
            // addresses, not indexes into the shortened list.
            var knife = new ItemDescriptor("knife");
            var rig = new ItemDescriptor("rig") {
                Grids = [new Grid([new(new("missing-case"), 0), new(new("med"), 3)])]
            };
            var gun = new ItemDescriptor("gun") {
                Slots = [(1, new("missing-sight")), (2, new("mount"))],
                StackSlots = [new StackSlot([new("round"), new("missing-round"), new("missing-round")])]
            };
            var root = new ItemDescriptor("equipment") {
                Slots = [(2, new("missing-pad")), (3, knife), (5, new("missing-visor")), (6, rig), (9, gun)]
            };
            Check(ReplayItems.Filter(root, _ => true) == 0 && root.Slots.Count == 5,
                "Installed mod items must remain visible");
            bool Available(ItemDescriptor item) => !item.TemplateId.StartsWith("missing-");
            int removed = ReplayItems.Filter(root, Available);
            Check(root.Slots.Count == 3 && root.Slots[0] == (3, knife) && root.Slots[1] == (6, rig) &&
                root.Slots[2] == (9, gun), "An unavailable pad or visor prevents EFT from loading the character");
            Check(rig.Grids[0].ContainedItems.Count == 1 && rig.Grids[0].ContainedItems[0].X == 3,
                "Missing grid item must not displace its neighbor");
            Check(gun.Slots.Count == 1 && gun.Slots[0].SlotNumber == 2 &&
                gun.StackSlots[0].ContainedItems.Count == 1 && gun.StackSlots[0].ContainedItems[0].TemplateId == "round",
                "Unsupported attachment or stacked ammo must not hide the weapon");
            Check(removed == 6 && ReplayItems.Filter(root, Available) == 0, "Filtering must be idempotent");
            Check(ReplayItems.Filter(root, _ => false) == 3 && root.Slots.Count == 0,
                "Keep the equipment root even if no gear is available");
            Console.WriteLine("PASS • missing templates in slots, containers and stacks, retained equipment and empty loadout");
        }
    }
}

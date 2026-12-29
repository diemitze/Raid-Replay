using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.BinarySerialization;
using EFT.InventoryLogic;
using EFT.NextObservedPlayer;

namespace RaidReplay
{
    // EFT serializes the equipment tree independently of the stash, profile and session.
    internal static class ReplayEquipment
    {
        const string EquipmentTemplate = "55d7217a4bdc2d86028b456d";
        static MongoID NewId() => new MongoID(Guid.NewGuid().ToString("N").Substring(0, 24));

        static void Detach(ItemDescriptor item)
        {
            item.Id = NewId();
            if (item.Slots != null)
                foreach (var slot in item.Slots) Detach(slot.ContainedItem);
            if (item.Grids != null)
                foreach (var grid in item.Grids)
                    foreach (var child in grid.ContainedItems) Detach(child.Item);
            if (item.StackSlots != null)
                foreach (var stack in item.StackSlots)
                    foreach (var child in stack.ContainedItems) Detach(child);
        }

        public static byte[] Encode(InventoryEquipment equipment)
        {
            var descriptor = new InventoryEquipmentDescriptor(equipment);
            Detach(descriptor.Items);
            var writer = new Mirror.NetworkWriter();
            BinarySerializationMirrorExtensions.WriteEFTInventoryEquipmentDescriptor(writer, descriptor);
            return writer.Position <= 1024 * 1024 ? writer.ToArray() : null;
        }

        // EFT aborts the whole character if even one item cannot be deserialized.
        // Use the live catalog (including installed mods) strictly for lookups.
        internal static void FilterUnavailable(InventoryEquipmentDescriptor snapshot)
        {
            var root = snapshot?.Items;
            if (root == null || !Singleton<ItemFactory>.Instantiated) return;
            var templates = Singleton<ItemFactory>.Instance?.ItemTemplates;
            if (templates == null || !templates.ContainsKey(root.TemplateId)) return;
            int removed = ReplayItems.Filter(root, item => templates.ContainsKey(item.TemplateId));
            if (removed > 0) Plugin.Log.Note($"Пропущено недоступных предметов в снимке • {removed}");
        }

        public static InventoryEquipment Load(RaidInfo raid, string directory)
        {
            var bytes = raid.EquipmentSnapshot;
            if (bytes != null && bytes.Length > 0 && bytes.Length <= 1024 * 1024)
            {
                try
                {
                    var reader = new Mirror.NetworkReader(new Il2CppSystem.ArraySegment<byte>(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(bytes)));
                    var snapshot = BinarySerializationMirrorExtensions.ReadEFTInventoryEquipmentDescriptor(reader);
                    if (snapshot.Items.TemplateId.ToString() == EquipmentTemplate)
                    {
                        FilterUnavailable(snapshot);
                        return snapshot.ToEquipment();
                    }
                }
                catch (Exception ex) { Plugin.Log.LogWarning("Снимок экипировки", ex); }
            }
            throw new InvalidOperationException(Language.Pick("Нет снимка снаряжения.", "Equipment snapshot unavailable."));
        }

        public static InventoryController Controller(InventoryEquipment equipment, Actor actor)
        {
            var inventory = new Inventory(equipment, null, null, null, null, null,
                new Il2CppSystem.Collections.Generic.Dictionary<EAreaType, CompoundItem>(), new Il2CppSystem.Collections.Generic.Dictionary<EBoundItem, MongoID>(),
                new Il2CppSystem.Collections.Generic.Dictionary<MongoID, int>(), new Il2CppSystem.Collections.Generic.List<MongoID>(), new Il2CppSystem.Collections.Generic.List<Diz.LanguageExtensions.Error>(), false);
            var identity = new ObservedPlayerInfoContainer
            {
                Id = NewId().ToString(), NickName = actor.Name,
                Side = actor.Side == "BEAR" ? EPlayerSide.Bear :
                       actor.Side == "USEC" ? EPlayerSide.Usec : EPlayerSide.Savage
            };
            return new InventoryController(new ObservedPlayerInventoryInfo(identity, inventory), true);
        }

    }
}

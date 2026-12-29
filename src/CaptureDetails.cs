using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed partial class RaidCapture
    {
        private static string Result(ExitStatus status)
        {
            switch (status)
            {
                case ExitStatus.Transit:
                case ExitStatus.Runner:
                case ExitStatus.Survived: return "ВЫЖИЛ";
                case ExitStatus.Killed: return "УБИТ";
                case ExitStatus.MissingInAction: return "ПРОПАЛ БЕЗ ВЕСТИ";
                default: return "ДЕЗЕРТИР";
            }
        }

        private static string Side(Profile profile)
        {
            var role = profile.Info.Settings?.Role;
            if (role == WildSpawnType.pmcBEAR) return "BEAR";
            if (role == WildSpawnType.pmcUSEC) return "USEC";
            if (role == WildSpawnType.pmcBot) return "РЕЙДЕР";
            if (role == WildSpawnType.exUsec) return "ОТСТУПНИК";
            if (profile.Side == EPlayerSide.Bear) return "BEAR";
            if (profile.Side == EPlayerSide.Usec) return "USEC";
            string type = role.ToString();
            if (type.StartsWith("boss", StringComparison.Ordinal)) return "БОСС";
            if (type.StartsWith("follower", StringComparison.Ordinal)) return "ОХРАНА";
            if (type.StartsWith("sectant", StringComparison.Ordinal)) return "СЕКТАНТ";
            if (type.StartsWith("infected", StringComparison.Ordinal)) return "ЗАРАЖЁННЫЙ";
            return "ДИКИЙ";
        }

        internal static string BodyPart(EBodyPart part)
        {
            switch (part)
            {
                case EBodyPart.Head: return "Голова";
                case EBodyPart.Chest: return "Грудь";
                case EBodyPart.Stomach: return "Живот";
                case EBodyPart.LeftArm: return "Левая рука";
                case EBodyPart.RightArm: return "Правая рука";
                case EBodyPart.LeftLeg: return "Левая нога";
                case EBodyPart.RightLeg: return "Правая нога";
                default: return "—";
            }
        }

        private void CaptureKill(Player victim, IPlayer attacker, DamageInfo hit, EBodyPart part, Actor actor)
        {
            // Use the same positions as Player.OnBeenKilledByAggressor.
            var kill = new Kill
            {
                Name = actor.Name, Side = actor.Side, Level = actor.Level, Time = Elapsed,
                BodyPart = BodyPart(part), Distance = Vector3.Distance(victim.Position, attacker.Position),
                Weapon = "—", Ammo = "—"
            };
            info.Kills.Add(kill);
            if (hit.Weapon != null)
            {
                kill.WeaponId = hit.Weapon.StringTemplateId;
                kill.Weapon = ItemName(hit.Weapon, true);
            }
            if ((hit.DamageType == EDamageType.Bullet || hit.DamageType == EDamageType.Blunt)
                && !string.IsNullOrWhiteSpace(hit.SourceId))
            {
                kill.AmmoId = hit.SourceId.ToString();
                var key = kill.AmmoId + " ShortName";
                string ammo = LocalizationManager.Instance.LocalizedValue(key);
                if (!string.IsNullOrWhiteSpace(ammo) && ammo != key) kill.Ammo = ammo;
            }
        }

        private static string ItemName(Item item, bool shortName = false)
        {
            string localized = shortName ? item.LocalizedShortName() : item.LocalizedName();
            if (!string.IsNullOrWhiteSpace(localized) && !localized.StartsWith(item.StringTemplateId, StringComparison.Ordinal))
                return localized;
            return item.Template?._name ?? "—";
        }

        internal static string SlotTitle(string slot)
        {
            switch (slot)
            {
                case "FirstPrimaryWeapon": return "На ремне";
                case "SecondPrimaryWeapon": return "За спиной";
                case "Holster": return "Кобура";
                case "Scabbard": return "Ножны";
                case "Backpack": return "Рюкзак";
                case "SecuredContainer": return "Подсумок";
                case "TacticalVest": return "Разгрузка";
                case "ArmorVest": return "Бронежилет";
                case "Pockets": return "Карманы";
                case "Eyewear": return "Очки";
                case "FaceCover": return "Лицо";
                case "Headwear": return "Голова";
                case "Earpiece": return "Наушники";
                case "Dogtag": return "Жетон";
                case "ArmBand": return "Повязка";
                default: return slot ?? "Снаряжение";
            }
        }

        private void CaptureGear(InventoryEquipment equipment)
        {
            if (equipment?.Slots == null) return;
            var seen = new HashSet<Item>();
            foreach (var slot in equipment.Slots)
            {
                try
                {
                    if (slot?.ContainedItem != null)
                        Snapshot(slot.ContainedItem, SlotTitle(slot.ID), info.Equipment, seen, 0);
                }
                catch (Exception ex) { Report("ячейка снаряжения", ex); }
            }
            info.Weight = equipment.GetEquipmentWeight();
            info.EquipmentSnapshot = ReplayEquipment.Encode(equipment);
        }

        // Copy display data only. No instance IDs, owner, addresses, traders,
        // inventory controller or mutable game items are exposed to the archive.
        private void Snapshot(Item item, string title, List<Gear> output, HashSet<Item> seen, int depth,
                              int grid = -1, int special = -1)
        {
            if (item == null || depth >= 20 || !seen.Add(item)) return;
            var g = new Gear
            {
                Slot = title, Name = ItemName(item), Template = item.StringTemplateId,
                Count = Math.Max(1, item.StackObjectsCount), Special = special
            };
            output.Add(g);
            if (grid >= 0 && item.CurrentAddress?.TryCast<GridItemAddress>() is { } address && address.LocationInGrid != null)
            {
                var pos = address.LocationInGrid;
                g.Grid = grid;
                g.X = pos.x;
                g.Y = pos.y;
                g.Rotated = pos.r == ItemRotation.Vertical;
            }
            if (depth <= 1)
            {
                try
                {
                    var size = item.CalculateCellSize();
                    g.Width = size.X;
                    g.Height = size.Y;
                }
                catch (Exception ex) { Report("размер предмета", ex); }
            }
            try
            {
                g.Details = item.TotalWeight.ToString("0.###") + " кг";
                if (item?.TryCast<Weapon>() is { } w)
                {
                    g.Details += $"  •  {w.AmmoCaliber}  •  Эргономика {w.ErgonomicsTotal:0}  •  Отдача {w.RecoilTotal:0}";
                    if (w.Repairable != null)
                        g.Details += $"  •  Прочность {w.Repairable.Durability:0.#}/{w.Repairable.MaxDurability:0.#}";
                }
                else if (item?.TryCast<Magazine>() is { } m)
                    g.Details += $"  •  Патроны {m.Count}/{m.MaxCount}";
            }
            catch (Exception ex) { Report("характеристики предмета", ex); }
            if (!(item?.TryCast<ContainerCollection>() is { } collection)) return;
            foreach (var holder in collection.Containers)
            {
                if (holder == null) continue;
                int index = -1, spec = -1;
                if (depth == 0 && holder?.TryCast<EFT.InventoryLogic.Grid>() is { } cells)
                {
                    if (g.Grids == null) g.Grids = new List<GearGrid>();
                    index = g.Grids.Count;
                    g.Grids.Add(new GearGrid { Width = cells.GridWidth, Height = cells.GridHeight });
                }
                if (holder?.TryCast<Slot>() is { } slot && slot.ID?.StartsWith("SpecialSlot", StringComparison.Ordinal) == true
                    && int.TryParse(slot.ID.Substring(11), out int number)) spec = number - 1;
                foreach (var child in holder.Items)
                {
                    try { Snapshot(child, holder.TryCast<Slot>() != null ? "Установлено" : "Содержимое", g.Children, seen, depth + 1, index, spec); }
                    catch (Exception ex) { Report("вложенный предмет", ex); }
                }
            }
        }
    }
}

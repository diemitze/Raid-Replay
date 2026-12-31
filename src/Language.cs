using System;

namespace RaidReplay
{
    internal static class Language
    {
        internal static bool Russian { get; private set; }

        internal static bool Update(string culture)
        {
            bool ru = string.Equals(culture, "ru", StringComparison.OrdinalIgnoreCase)
                || culture?.StartsWith("ru-", StringComparison.OrdinalIgnoreCase) == true
                || culture?.StartsWith("ru_", StringComparison.OrdinalIgnoreCase) == true;
            if (Russian == ru) return false;
            Russian = ru;
            return true;
        }

        internal static string Pick(string ru, string en) => Russian ? ru : en;

        // Older recordings store these labels in Russian. Keep their on-disk values stable.
        internal static string Saved(string value)
        {
            if (Russian) return value;
            switch (value)
            {
                case "ВЫЖИЛ": return "SURVIVED";
                case "УБИТ": return "KILLED";
                case "КЛИП": return "CLIP";
                case "ПРОПАЛ БЕЗ ВЕСТИ": return "MISSING IN ACTION";
                case "ДЕЗЕРТИР": return "LEFT THE ACTION";
                case "РЕЙДЕР": return "RAIDER";
                case "ОТСТУПНИК": return "ROGUE";
                case "БОСС": return "BOSS";
                case "ОХРАНА": return "GUARD";
                case "СЕКТАНТ": return "CULTIST";
                case "ЗАРАЖЁННЫЙ": return "INFECTED";
                case "ДИКИЙ": return "SCAV";
                case "Голова": return "Head";
                case "Грудь": return "Thorax";
                case "Живот": return "Stomach";
                case "Левая рука": return "Left arm";
                case "Правая рука": return "Right arm";
                case "Левая нога": return "Left leg";
                case "Правая нога": return "Right leg";
                default: return value;
            }
        }

        internal static string Details(string value) => Russian ? value : value?.Replace(" кг", " kg").Replace("Эргономика", "Ergonomics")
            .Replace("Отдача", "Recoil").Replace("Прочность", "Durability")
            .Replace("Патроны", "Ammo");
    }
}

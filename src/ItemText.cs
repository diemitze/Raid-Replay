namespace RaidReplay
{
    internal static class ItemText
    {
        internal static string Name(string template, string fallback, bool shortName = true)
        {
            if (string.IsNullOrEmpty(template)) return fallback;
            string key = template + (shortName ? " ShortName" : " Name");
            string localized = EFT.LocalizationManager.Instance.LocalizedValue(key);
            return string.IsNullOrWhiteSpace(localized) || localized == key ? fallback : localized;
        }
    }
}

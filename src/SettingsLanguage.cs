using System;
using System.ComponentModel;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;

namespace RaidReplay
{
    public sealed partial class Plugin
    {
        // Keep the original section and keys on disk. F12 reads these attributes on each open.
        static ConfigDescription RecordingSetting(string key, AcceptableValueBase limits = null)
        {
            bool rate = key == "Частота";
            string title = rate ? Language.Pick(key, "Frame rate") : Language.Pick(key, "Enable recording");
            string help = rate
                ? Language.Pick("Кадров в секунду со следующего рейда.", "Frames per second starting with the next raid.")
                : Language.Pick("Записывать новые рейды. Архив доступен и без записи.",
                    "Record new raids. The archive is available even when recording is off.");
            return new ConfigDescription(help, limits, new CategoryAttribute(Language.Pick("Запись", "Recording")),
                new DisplayNameAttribute(title), new DescriptionAttribute(help));
        }

        void RefreshSettings()
        {
            foreach (var entry in new ConfigEntryBase[] { hz, record })
            {
                var description = entry.Description;
                var updated = RecordingSetting(entry.Definition.Key, description.AcceptableValues);
                Array.Copy(updated.Tags, description.Tags, updated.Tags.Length);
            }

            // Configuration Manager caches the visible rows while F12 is open.
            foreach (var plugin in IL2CPPChainloader.Instance.Plugins.Values)
            {
                var manager = plugin.Instance;
                if (manager == null || manager.GetType().FullName != "ConfigurationManager.ConfigurationManager") continue;
                var type = manager.GetType();
                try
                {
                    if (type.GetProperty("DisplayingWindow")?.GetValue(manager) is bool open && open)
                        type.GetMethod("BuildSettingList")?.Invoke(manager, null);
                }
                catch (Exception ex)
                {
                    Log.LogWarning("Raid Replay | F12 refresh", ex);
                }
                break;
            }
        }
    }
}

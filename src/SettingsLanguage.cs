using System.ComponentModel;
using BepInEx.Configuration;

namespace RaidReplay
{
    internal static class RecordingConfig
    {
        internal static (ConfigEntry<int> Hz, ConfigEntry<bool> Record, ConfigEntry<bool> Distant) Bind(ConfigFile file)
        {
            // Consume legacy entries before saving. Keep factory defaults independent of the migrated values.
            bool save=file.SaveOnConfigSet;
            file.SaveOnConfigSet=false;
            try
            {
                ConfigEntry<T> Setting<T>(string name,string legacy,T initial,ConfigDescription description)
                {
                    var current=file.Bind("Recording",name,initial,description);
                    var previous=file.Bind("Запись",legacy,current.Value);
                    file.Remove(previous.Definition);
                    current.Value=previous.Value;
                    return current;
                }

                var hz=Setting("Frame rate","Частота",30,new ConfigDescription(
                    "Frames per second starting with the next raid.",new AcceptableValueList<int>(20,30,60)));
                var record=Setting("Enable recording","Включить",true,new ConfigDescription(
                    "Record new raids. The archive is available even when recording is off."));
                var distant=Setting("Distant animations","Дальние анимации",true,new ConfigDescription(
                    "Keep far bots animating so replays show them. Costs some FPS; turn off to save it."));
                if(save)file.Save();
                return (hz,record,distant);
            }
            finally { file.SaveOnConfigSet=save; }
        }
    }
}

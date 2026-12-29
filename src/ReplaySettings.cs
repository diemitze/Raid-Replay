using System.ComponentModel;
using BepInEx.Configuration;

namespace RaidReplay
{
    internal sealed class ReplaySettings
    {
        // Keep enough width for all three archive columns at maximum zoom.
        internal const int MinZoom=80, MaxZoom=115, MaxLimit=9999;
        internal readonly ConfigEntry<int> Hz, Zoom, Limit;
        internal readonly ConfigEntry<bool> Record, AutoClean, NormalPaths, TacticalPaths;
        internal int RecordingHz => Record.Value ? Hz.Value : 0;
        internal float TrailSeconds(bool tactical) => (tactical ? TacticalPaths : NormalPaths).Value ? 2.8f : .07f;

        internal ReplaySettings(ConfigFile file, ConfigEntry<bool> record, ConfigEntry<int> hz)
        {
            Record=record;
            Hz=hz;
            ConfigEntry<T> Bind<T>(string key,T value,AcceptableValueBase limits=null) =>
                file.Bind("Raid Replay",key,value,new ConfigDescription("",limits,new BrowsableAttribute(false)));
            Zoom=Bind("ScalePercent",100,new AcceptableValueRange<int>(MinZoom,MaxZoom));
            NormalPaths=Bind("LongTrailsNormal",false);
            TacticalPaths=Bind("LongTrailsTactical",true);
            AutoClean=Bind("AutoCleanup",false);
            Limit=Bind("RecordingLimit",30,new AcceptableValueRange<int>(1,MaxLimit));
        }
    }
}

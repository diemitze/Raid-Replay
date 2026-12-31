using System.ComponentModel;
using BepInEx.Configuration;
using UnityEngine;

namespace RaidReplay
{
    internal enum ClipCorner { TopLeft, TopRight, BottomLeft, BottomRight }

    internal sealed class ReplaySettings
    {
        // Keep enough width for all three archive columns at maximum zoom.
        internal const int MinZoom=80, MaxZoom=115, MaxLimit=9999;
        internal readonly ConfigEntry<int> Hz, Zoom, Limit;
        internal readonly ConfigEntry<bool> Record, AutoClean, NormalPaths, TacticalPaths;
        internal readonly ConfigEntry<bool> ClipsOnly, ClipDeath, ClipWidget;
        internal readonly ConfigEntry<ClipCorner> WidgetCorner;
        internal readonly ConfigEntry<int> ShortClip, LongClip, Brightness;
        internal readonly ConfigEntry<bool> Trajectories, Muted, Tactical;
        internal readonly ConfigEntry<int> Speed, Vision;
        internal readonly ConfigEntry<KeyCode> ShortKey, LongKey, RecordKey;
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
            ConfigEntry<T> Clips<T>(string key,T value,string description,AcceptableValueBase limits=null) =>
                file.Bind("Clips",key,value,new ConfigDescription(description,limits));
            ClipsOnly=Clips("Only save clips",false,"Keep the raid in memory and save only what the hotkeys pick. Applies from the next raid.");
            ClipDeath=Clips("Clip on death",true,"In clip mode, save the long clip when you die.");
            ShortClip=Clips("Short clip seconds",15,"Length saved by the short clip key.",new AcceptableValueRange<int>(5,300));
            LongClip=Clips("Long clip seconds",60,"Length saved by the long clip key.",new AcceptableValueRange<int>(5,300));
            ClipWidget=Clips("Clip widget",true,"Show the clip panel in raid. Off leaves only the clip popup and a small REC timer.");
            WidgetCorner=Clips("Widget corner",ClipCorner.TopLeft,"Screen corner of the clip panel.");
            ShortKey=Clips("Short clip key",KeyCode.F8,"Save the last seconds (short).");
            LongKey=Clips("Long clip key",KeyCode.F9,"Save the last seconds (long).");
            RecordKey=Clips("Record key",KeyCode.F10,"Start and stop recording a clip.");
            Speed=file.Bind("Replay","Speed step",3,new ConfigDescription("Last used playback speed.",new AcceptableValueRange<int>(0,7)));
            Vision=file.Bind("Replay","Vision mode",0,new ConfigDescription("Last used vision: normal, night, thermal.",new AcceptableValueRange<int>(0,2)));
            Muted=file.Bind("Replay","Muted",false,"Last used sound state.");
            Tactical=file.Bind("Replay","Tactical view",false,"Last used view.");
            Trajectories=file.Bind("Replay","Grenade trajectories",true,"Draw grenade paths in the replay. G toggles.");
            Brightness=file.Bind("Replay","Brightness percent",140,new ConfigDescription("Tactical view light. [ and ] change it while watching.",new AcceptableValueRange<int>(100,250)));
        }
    }
}

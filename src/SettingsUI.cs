using System;
using System.Threading.Tasks;
using UnityEngine;
using BepInEx.Configuration;
using static RaidReplay.ReplayUI;
using static RaidReplay.Language;

namespace RaidReplay
{
    // Shared by the archive and the paused viewer. Only the archive can delete raids.
    internal readonly struct SettingsUI
    {
        internal const float Width = 700, Height = 532;
        readonly float x, y;
        readonly bool interactive;
        readonly ReplaySettings settings;
        const float left = 26, right = Width - left;

        internal SettingsUI(float x, float y, ReplaySettings settings, bool interactive)
        {
            this.x=x;
            this.y=y;
            this.settings=settings;
            this.interactive=interactive;
        }

        void Section(int top, Glyph icon, string title)
        {
            Fill(new Rect(x+1,y+top+1,Width-2,57),new Color32(27,39,44,255));
            Icon(icon,x+left,y+top+29,22,Sand);
            Label(x+left+36,y+top,Width-90,58,title,19,White,true);
        }

        void Caption(int top,string text) => Label(x+left,y+top,340,40,text,19,White);
        void Hint(int top,string text) => Label(x+left,y+top,Width-2*left,50,text,16,Muted,false,TextAnchor.UpperLeft,true);

        bool Key(float first,int top,float width,string title,Surface face=Surface.Card,bool enabled=true,Glyph glyph=Glyph.None)
        {
            var r=new Rect(x+first,y+top,width,40);
            bool active=interactive && enabled;
            Control(r,glyph,title,active && Pixels(r).Contains(Event.current.mousePosition),face,17,enabled,face==Surface.Solid);
            return active && GUI.Button(Pixels(r),GUIContent.none,GUIStyle.none);
        }

        void Toggle(int top,string label,ConfigEntry<bool> option)
        {
            Caption(top,label);
            if(Key(right-182,top,89,Pick("Выкл.","Off"),option.Value ? Surface.Card : Surface.Solid))option.Value=false;
            if(Key(right-89,top,89,Pick("Вкл.","On"),option.Value ? Surface.Solid : Surface.Card))option.Value=true;
        }

        void Stepper(int top,string label,ConfigEntry<int> value,int min,int max,int step,bool percent)
        {
            Caption(top,label);
            int current=value.Value;
            if(Key(right-275,top,52,percent ? "−10%" : "−10",enabled:current>min))value.Value=Math.Max(min,current-10);
            if(Key(right-219,top,40,"",enabled:current>min,glyph:Glyph.Minus))value.Value=Math.Max(min,current-step);
            Label(x+right-179,y+top,83,40,current+(percent ? "%" : ""),20,Gold,true,TextAnchor.MiddleCenter);
            if(Key(right-96,top,40,"",enabled:current<max,glyph:Glyph.Plus))value.Value=Math.Min(max,current+step);
            if(Key(right-52,top,52,percent ? "+10%" : "+10",enabled:current<max))value.Value=Math.Min(max,current+10);
        }

        internal void Playback(Action showReport)
        {
            Box(new Rect(x,y,Width,Height),Surface.Modal);
            Section(0,Glyph.Camera,Pick("ПРОСМОТР","PLAYBACK"));
            Stepper(78,Pick("Масштаб интерфейса","Interface scale"),settings.Zoom,ReplaySettings.MinZoom,ReplaySettings.MaxZoom,5,true);
            Hint(127,Pick("Масштаб применяется к архиву и повтору.","Applies to the archive and replay controls."));
            Label(x+left,y+173,Width-2*left,33,Pick("ДОЛГИЕ ТРАЕКТОРИИ ВЫСТРЕЛОВ","LONG-LASTING SHOT TRAILS"),16,Sand,true);
            Toggle(216,Pick("Обычный режим","Normal mode"),settings.NormalPaths);
            Toggle(269,Pick("Тактический режим","Tactical mode"),settings.TacticalPaths);
            Hint(321,Pick("След выстрела остаётся на экране 2,8 с вместо 0,07 с.","Shot trails stay visible for 2.8 seconds instead of 0.07 seconds."));
            Section(376,Glyph.Alert,Pick("ДИАГНОСТИКА","DIAGNOSTICS"));
            Label(x+left,y+454,402,53,Plugin.Log.Location,16,Muted,false,TextAnchor.MiddleLeft,true);
            if(Key(right-221,460,221,Plugin.Log.ReportLabel,enabled:Plugin.Log.ReportAvailable))showReport();
        }

        internal bool Archive(int count,int starred,string size)
        {
            Box(new Rect(x,y,Width,Height),Surface.Modal);
            Section(0,Glyph.Archive,Pick("ЗАПИСЬ И АРХИВ","RECORDING AND ARCHIVE"));
            Toggle(66,Pick("Записывать новые рейды","Record new raids"),settings.Record);
            string keys=$"{settings.ShortKey.Value} / {settings.LongKey.Value} / {settings.RecordKey.Value}".Replace("Keypad","Num").Replace("Alpha","");
            Toggle(111,Pick("Только клипы  ","Clips only  ")+keys,settings.ClipsOnly);
            Toggle(156,Pick("Панель клипов в рейде","Clip widget in raid"),settings.ClipWidget);
            Caption(204,Pick("Частота записи, Гц","Recording rate, Hz"));
            for(int i=0;i<3;i++)
            {
                int rate=i==0 ? 20 : i==1 ? 30 : 60;
                if(Key(right-182+i*62,204,58,rate.ToString(),settings.Hz.Value==rate ? Surface.Solid : Surface.Card))
                    settings.Hz.Value=rate;
            }
            Fill(new Rect(x+left,y+254,Width-2*left,1),Line);
            Toggle(264,Pick("Автоочистка","Auto cleanup"),settings.AutoClean);
            Stepper(312,Pick("Лимит записей","Recording limit"),settings.Limit,1,ReplaySettings.MaxLimit,1,false);
            int excess=Math.Max(0,count-starred-settings.Limit.Value+1);
            string hint=Pick("Избранное не входит в лимит. ","Favorites do not count toward the limit. ");
            if(!settings.AutoClean.Value)
                hint+=Pick("Автоочистка выключена.","Auto cleanup is off.");
            else if(excess>0)
                hint+=Pick($"При начале следующей записи удалятся самые старые рейды ({excess}).",
                    $"The next recording will remove the oldest raids ({excess}).");
            else
                hint+=Pick("При достижении лимита новая запись заменит самую старую.","At the limit, a new recording replaces the oldest one.");
            Hint(362,hint);
            Fill(new Rect(x+left,y+430,Width-2*left,1),Line);
            Label(x+left,y+460,209,40,Pick("Всего записей  ·  ","Total recordings  ·  ")+count,18,Muted);
            Label(x+left+210,y+460,116,40,size,18,Sand,true,TextAnchor.MiddleRight);
            return Key(right-304,460,304,Pick("Удалить все записи","Delete all recordings"),count>0 ? Surface.Danger : Surface.Card,count>0,Glyph.Delete);
        }
    }

    internal sealed partial class ArchiveUI
    {
        Task<long?> archiveBytes;

        void MeasureArchive()
        {
            var profile=library;
            var snapshot=all.ToArray();
            archiveBytes=snapshot.Length==0 ? Task.FromResult<long?>(0)
                : Task.Run(()=>profile.RecordingBytes(snapshot));
        }

        void DrawSettings(Rect area)
        {
            float x=area.center.x-SettingsUI.Width-10, y=area.center.y-SettingsUI.Height/2+26;
            Label(x,y-64,600,48,Pick("НАСТРОЙКИ","SETTINGS"),26,White,true);
            Label(x+SettingsUI.Width,y-64,SettingsUI.Width+20,48,Pick("Изменения сохраняются автоматически","Changes are saved automatically"),
                16,Muted,false,TextAnchor.MiddleRight);
            var recording=new SettingsUI(x,y,settings,interactive);
            var viewing=new SettingsUI(x+SettingsUI.Width+20,y,settings,interactive);
            string size=archiveBytes?.IsCompletedSuccessfully==true ? ArchiveSize(archiveBytes.Result)
                : archiveBytes?.IsFaulted==true ? "—" : "…";
            if(recording.Archive(all.Count,favorites.Count,size))pendingDelete=all.ToArray();
            viewing.Playback(Plugin.Log.ShowReport);
        }
    }
}

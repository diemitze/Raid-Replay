using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace RaidReplay
{
    // Clip mode: the raid is only buffered in memory, hotkeys decide what reaches the disk.
    public sealed partial class Plugin
    {
        const float RecordLimit=600;
        readonly List<Task> saves=new List<Task>();
        readonly object saving=new object();
        RaidInfo clipRaid;
        float recordFrom=-1,popupFrom,popupChanged,popupUntil;
        string popupTitle,popupDetail,staging;
        Color popupTint;
        volatile bool saveFailed,saveDone;
        bool writerWarned;

        void BeginClips(RaidInfo info)
        {
            clipRaid=info;
            recordFrom=-1;
            popupUntil=0;
            saveDone=saveFailed=writerWarned=false;
            staging=Path.Combine(home,"Raids",profile,"staging");
            if(Directory.Exists(staging)) Directory.Delete(staging,true);
            Directory.CreateDirectory(staging);
            tape=new TapeWriter(Math.Max(settings.ShortClip.Value,settings.LongClip.Value)+1);
        }

        void ClipKeys()
        {
            if(clipRaid==null || tape==null) return;
            float now=tape.LastTime;
            if(tape.Error!=null && !writerWarned)
            {
                writerWarned=true;
                Log.LogWarning("Clip recording stopped",tape.Error);
                Show(Language.Pick("Запись остановлена", "Recording stopped"),Language.Pick("Буфер ещё можно сохранить", "The buffer can still be saved"),ReplayUI.Red);
            }
            if(Input.GetKeyDown(settings.ShortKey.Value)) SaveLast(now,settings.ShortClip.Value);
            else if(Input.GetKeyDown(settings.LongKey.Value)) SaveLast(now,settings.LongClip.Value);
            else if(Input.GetKeyDown(settings.RecordKey.Value))
            {
                if(recordFrom<0)
                {
                    recordFrom=now;
                    tape.Hold(now);
                    Show(Language.Pick("Запись клипа начата", "Clip recording started"),
                        $"{Key(settings.RecordKey)}  "+Language.Pick("остановить","to stop"),ReplayUI.Red);
                }
                else StopClip();
            }
            if(recordFrom>=0 && now-recordFrom>=RecordLimit) StopClip();
        }

        void SaveLast(float now,int seconds)
        {
            if(!SaveClip(Math.Max(0,now-seconds),"КЛИП")) return;
            int length=Math.Min(seconds,(int)now);
            Show(Language.Pick("Клип сохраняется", "Saving clip"),
                Language.Pick($"Последние {length} с", $"Last {length} s"),ReplayUI.Sand);
        }

        void StopClip()
        {
            string length=ReplayUI.Clock(tape.LastTime-recordFrom);
            bool queued=SaveClip(recordFrom,"КЛИП");
            recordFrom=-1;
            tape.Hold(float.MaxValue);
            if(queued) Show(Language.Pick("Клип сохраняется", "Saving clip"),length,ReplayUI.Sand);
        }

        bool SaveClip(float from,string result)
        {
            try
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var clip=new Clip(clipRaid,from,tape.LastTime,result)
                {
                    Sound=effects?.Snapshot(from-2),
                    Models=visuals?.Snapshot(),
                    Doors=doors?.Snapshot(),
                    Lighting=lighting?.Snapshot()
                };
                Log.LogInfo($"Clip snapshot | {timer.Elapsed.TotalMilliseconds:0.0} ms on the game thread");
                var library=recording;
                int limit=settings.AutoClean.Value ? settings.Limit.Value : 0;
                bool queued=tape.Take(from,chunks=>
                {
                    var task=Task.Run(()=>
                    {
                        try
                        {
                            lock(saving) clip.Write(library,chunks,limit);
                            saveDone=true;
                            Log.LogInfo($"Clip saved | {clip.Info.Duration:F1}s chunks={chunks.Count}");
                        }
                        catch(Exception e) { saveFailed=true; Log.LogWarning("Clip save", e); }
                    });
                    lock(saves) saves.Add(task);
                });
                if(!queued) saveFailed=true;
                return queued;
            }
            catch(Exception e) { saveFailed=true; Log.LogWarning("Clip save", e); return false; }
        }

        void EndClips(RaidInfo info)
        {
            try
            {
                if(tape!=null && tape.Frames>0)
                {
                    if(recordFrom>=0) SaveClip(recordFrom,info.Result=="УБИТ" ? info.Result : "КЛИП");
                    else if(info.Result=="УБИТ" && settings.ClipDeath.Value)
                        SaveClip(Math.Max(0,tape.LastTime-settings.LongClip.Value),info.Result);
                }
            }
            finally
            {
                var sound=effects;
                effects=null;
                sound?.Cancel();
                doors=null;
                lighting=null;
                var saved=tape;
                tape=null;
                clipRaid=null;
                recordFrom=-1;
                try { visuals?.Dispose(); }
                catch(Exception e) { Log.LogWarning("Завершение записи моделей", e); }
                visuals=null;
                string folder=staging;
                Finishing(()=>
                {
                    // Waits for the writer thread, which starts the pending saves.
                    saved?.Dispose();
                    lock(saves) { Task.WaitAll(saves.ToArray()); saves.Clear(); }
                    Directory.Delete(folder,true);
                });
            }
        }

        static string Key(BepInEx.Configuration.ConfigEntry<KeyCode> key) =>
            key.Value.ToString().Replace("Keypad","Num").Replace("Alpha","");

        void Show(string title,string detail,Color tint)
        {
            float time=Time.unscaledTime;
            // A popup that is already up changes in place instead of sliding in again.
            if(time>=popupUntil) popupFrom=time;
            popupChanged=time;
            popupUntil=time+3;
            popupTitle=title;
            if(detail!=null) popupDetail=detail;
            popupTint=tint;
        }

        void DrawClipStatus()
        {
            if(clipRaid==null || tape==null) return;
            if(saveFailed)
            {
                saveFailed=false;
                saveDone=false;
                Show(Language.Pick("Клип не сохранён", "Clip not saved"),Language.Pick("См. журнал", "See the log"),ReplayUI.Red);
            }
            else if(saveDone)
            {
                saveDone=false;
                Show(Language.Pick("Клип сохранён", "Clip saved"),null,ReplayUI.Gold);
            }
            if(Event.current.type!=EventType.Repaint) return;

            ReplayUI.ScalePercent=settings.Zoom.Value;
            float taken=DrawWidget();
            if(Time.unscaledTime<popupUntil) DrawPopup(taken);
        }

        const float Margin=18;

        bool RightSide => settings.WidgetCorner.Value is ClipCorner.TopRight or ClipCorner.BottomRight;

        float CornerY(float height,float offset) =>
            settings.WidgetCorner.Value is ClipCorner.TopLeft or ClipCorner.TopRight
                ? Margin+offset : Screen.height/ReplayUI.Scale-height-Margin-offset;

        // Returns how much of the corner it uses, so the popup can sit next to it.
        float DrawWidget()
        {
            bool recording=recordFrom>=0, full=settings.ClipWidget.Value;
            // The idle widget stays out of the way of the inventory and menus.
            if(!recording && (!full || Cursor.visible)) return 0;

            string hint=recording
                ? $"{Key(settings.RecordKey)}  "+Language.Pick("остановить и сохранить","stop and save")
                : $"{Key(settings.ShortKey)}  {settings.ShortClip.Value}s     {Key(settings.LongKey)}  {settings.LongClip.Value}s     {Key(settings.RecordKey)}  REC";
            float width=full ? Math.Max(280,ReplayUI.Width(hint,14)+28) : 180;
            float height=full ? 64 : 40;
            float x=RightSide ? Screen.width/ReplayUI.Scale-width-Margin : Margin;
            float y=CornerY(height,0);
            ReplayUI.Box(new Rect(x,y,width,height),Surface.Tag);

            float now=tape.LastTime;
            if(recording)
            {
                ReplayUI.Icon(Glyph.Diamond,x+12,y+20,16,ReplayUI.Red);
                ReplayUI.Label(x+36,y+6,120,28,"REC",17,ReplayUI.Red,true);
                ReplayUI.Label(x+width-112,y+6,100,28,ReplayUI.Clock(now-recordFrom),17,ReplayUI.White,true,TextAnchor.MiddleRight);
            }
            else
            {
                ReplayUI.Icon(Glyph.Camera,x+12,y+20,17,ReplayUI.Sand);
                ReplayUI.Label(x+36,y+6,120,28,Language.Pick("КЛИПЫ","CLIPS"),16,ReplayUI.White,true);
                ReplayUI.Label(x+width-132,y+6,120,28,ReplayUI.Clock(Math.Min(now,settings.LongClip.Value)),16,ReplayUI.Gold,false,TextAnchor.MiddleRight);
            }
            if(full) ReplayUI.Label(x+12,y+34,width-24,24,hint,14,ReplayUI.Muted);
            return height+8;
        }

        void DrawPopup(float offset)
        {
            float time=Time.unscaledTime;
            float enter=Mathf.Clamp01((time-popupFrom)/.35f), leave=Mathf.Clamp01((popupUntil-time)/.25f);
            // Ease out with a small overshoot on the way in, accelerate on the way out.
            float t=enter-1, slide=Math.Min(1+t*t*(2.7f*t+1.7f),1-(1-leave)*(1-leave));
            float alpha=Math.Min(Mathf.Clamp01(enter*2),leave);
            float pulse=Mathf.Clamp01(1-(time-popupChanged)/.3f);

            Color Faded(Color color,float amount=1) { color.a*=alpha*amount; return color; }

            float width=Math.Max(260,Math.Max(ReplayUI.Width(popupTitle,17,true),ReplayUI.Width(popupDetail,14))+72);
            const float height=58;
            float hidden=(width+Margin)*(1-slide);
            float x=RightSide ? Screen.width/ReplayUI.Scale-width-Margin+hidden : Margin-hidden;
            float y=CornerY(height,offset);
            var area=new Rect(x,y,width,height);

            ReplayUI.Fill(area,Faded(new Color32(5,7,8,230)));
            ReplayUI.Fill(area,Faded(popupTint,.22f*pulse));
            ReplayUI.Frame(area,Faded(popupTint,.45f));
            ReplayUI.Fill(new Rect(x,y,4,height),Faded(popupTint));
            float size=22+10*pulse*pulse;
            ReplayUI.Icon(Glyph.Camera,x+31-size/2,y+height/2,size,Faded(popupTint));
            ReplayUI.Label(x+56,y+7,width-64,25,popupTitle,17,Faded(ReplayUI.White),true);
            ReplayUI.Label(x+56,y+31,width-64,20,popupDetail,14,Faded(ReplayUI.Muted));
            float left=Mathf.Clamp01((popupUntil-time)/(popupUntil-popupChanged));
            ReplayUI.Fill(new Rect(x+4,y+height-3,(width-4)*left,3),Faded(popupTint,.8f));
        }
    }
}

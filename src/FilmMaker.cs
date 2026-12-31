using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        FilmProject film;
        FilmExport export;
        FilmAudio filmAudio;
        enum FilmPanel { Edit, Output, Help, Result, Leave, Welcome }
        FilmPanel filmPanel;
        bool plan, showGuide, showPath=true, loop, cursorBefore, saved=true, withAudio=true;
        float resumeAt, exportStart, noticeEnd;
        string notice, result, resultFile;
        readonly List<FilmProject> undo=new(),redo=new();
        static string Tr(string ru,string en) => Language.Pick(ru,en);

        void OpenFilm()
        {
            film=FilmProject.Load(directory,info.Id,info.Duration,info.Actors.Count);
            paused=true;
            filmPanel=FilmPanel.Welcome;
            time=film.In;
            subject=info.LocalActor;
            railSpan=Math.Max(info.Duration,.01f);
            Plugin.Log.Note($"FilmMaker | keys={film.Keys.Count} fps={film.Fps} range={film.In:F3}..{film.Out:F3}");
        }
        void DisposeFilm()
        {
            CleanView(false);
            export?.Dispose();
            export=null;
            filmAudio=null;
        }
        void CleanView(bool on)
        {
            if(on==hidden)return;
            if(on)cursorBefore=Cursor.visible;
            Cursor.visible=on ? false : cursorBefore;
            hidden=on;
            flying=false;
            filmDrag=FilmDrag.None;
        }
        void FilmBack()
        {
            if(export!=null){FinishExport(true);return;}
            if(filmDrag!=FilmDrag.None)
            {
                if(keyMoved)SaveFilm();
                filmDrag=FilmDrag.None;
                keyMoved=seekDrag=false;
                return;
            }
            if(hidden){CleanView(false);paused=true;return;}
            if(filmPanel!=FilmPanel.Edit){filmPanel=FilmPanel.Edit;return;}
            if(plan){plan=false;return;}
            if(edited || !saved){paused=true;filmPanel=FilmPanel.Leave;return;}
            Leave();
        }
        void NotifyFilm(string message)
        {
            notice=message;
            noticeEnd=Time.unscaledTime+4;
        }
        void Checkpoint()
        {
            if(undo.Count>=50)undo.RemoveAt(0);
            undo.Add(film.Clone());
            redo.Clear();
        }
        bool SaveFilm()
        {
            try
            {
                film.Save(directory);
                saved=info.HasFilm=true;
                return true;
            }
            catch(Exception e)
            {
                saved=false;
                Plugin.Log.LogWarning("FilmMaker • сохранение",e);
                NotifyFilm(Tr("Не удалось сохранить film.json. Проверьте папку рейда.","Cannot save film.json. Check the recording folder."));
                return false;
            }
        }
        void UndoFilm(bool forward)
        {
            if(edited && !forward)
            {
                draft=null;
                edited=false;
                return;
            }
            var stack=forward?redo:undo;
            if(stack.Count==0)return;
            (forward?undo:redo).Add(film);
            film=stack[^1];
            stack.RemoveAt(stack.Count-1);
            draft=null;
            FilmSeek(time);
            SaveFilm();
        }
        void SaveKey()
        {
            var key=BeginCameraEdit().Clone();
            key.Time=time;
            RememberWorld(key,ResolveFilm(key));
            Checkpoint();
            int index=film.Put(key);
            draft=null;
            edited=false;
            keyScroll=Math.Max(0,index-2);
            if(SaveFilm())NotifyFilm(Tr("Ключ сохранён   /   ","Key saved   /   ")+FilmTime(time));
        }
        void RemoveKey()
        {
            int index=film.Find(time);
            if(index<0)return;
            paused=true;
            Checkpoint();
            if(film.Keys.Count==1)draft=film.Keys[index].Clone();
            else draft=null;
            edited=false;
            film.Keys.RemoveAt(index);
            SaveFilm();
        }
        void FilmSeek(float t)
        {
            paused=true;
            if(film.Keys.Count>0){draft=null;edited=false;}
            Seek(t);
            CenterTimeline();
            int index=film.Find(time);
            if(index>=0)
            {
                keyScroll=Math.Max(0,index-2);
                if(film.Keys[index].Actor>=0)subject=film.Keys[index].Actor;
            }
        }
        void NextKey(bool forward)
        {
            var key=forward ? film.Keys.Find(k=>k.Time>time+.001f) : film.Keys.FindLast(k=>k.Time<time-.001f);
            if(key!=null)FilmSeek(key.Time);
        }
        void SetLimit(bool end)
        {
            if(end ? time<=film.In : time>=film.Out)
            {
                NotifyFilm(Tr("Конец должен быть позже начала.","Out must be later than In."));
                return;
            }
            Checkpoint();
            if(end)film.Out=time;else film.In=time;
            SaveFilm();
        }
        void FilmPlay(bool fromStart=false)
        {
            if(!fromStart && !paused){paused=true;return;}
            if(film.TotalFrames==0)return;
            if(film.Keys.Count>0){draft=null;edited=false;}
            if(fromStart || time>=film.Out || time<film.In)Seek(film.In);
            paused=false;
            plan=false;
            flying=false;
        }
        bool FilmTick()
        {
            if(export!=null)
            {
                if(export.Finished || export.Error!=null){FinishExport(false);return false;}
                if(!export.CanWrite)return false;
                time=film.FrameTime(export.Written);
                return true;
            }
            bool Down(KeyCode c)=>Input.GetKeyDown(c);
            if(filmPanel==FilmPanel.Welcome)
            {
                if(Down(KeyCode.Return) || Down(KeyCode.KeypadEnter))filmPanel=FilmPanel.Edit;
                return true;
            }
            if(filmDrag!=FilmDrag.None)return true;
            if(Down(KeyCode.F1) && !hidden && filmPanel is FilmPanel.Edit or FilmPanel.Help)
            {
                paused=true;
                filmPanel=filmPanel==FilmPanel.Help ? FilmPanel.Edit : FilmPanel.Help;
            }
            if(filmPanel!=FilmPanel.Edit)return true;
            if(Down(KeyCode.H)){plan=false;CleanView(!hidden);}
            if(hidden && Cursor.visible)Cursor.visible=false;
            if(Down(KeyCode.Space))FilmPlay();
            if(Down(KeyCode.M))sound.Muted=!sound.Muted;
            if(!hidden)
            {
                bool ctrl=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                if(ctrl)
                {
                    if(Down(KeyCode.Z))UndoFilm(false);
                    if(Down(KeyCode.Y))UndoFilm(true);
                    if(Down(KeyCode.S)) {if(edited)SaveKey();else SaveFilm();}
                }
                else
                {
                    if(Down(KeyCode.K))SaveKey();
                    if(Down(KeyCode.Delete))RemoveKey();
                    if(Down(KeyCode.I))SetLimit(false);
                    if(Down(KeyCode.O))SetLimit(true);
                    if(Down(KeyCode.LeftArrow))NextKey(false);
                    if(Down(KeyCode.RightArrow))NextKey(true);
                    if(Down(KeyCode.Comma))FilmSeek(time-film.Speed/film.Fps);
                    if(Down(KeyCode.Period))FilmSeek(time+film.Speed/film.Fps);
                    if(Down(KeyCode.Home))FilmSeek(film.In);
                    if(Down(KeyCode.End))FilmSeek(film.Out);
                    if(Down(KeyCode.Tab))TogglePlan();
                }
                if(!ctrl)MoveFilmCamera();
            }
            if(!paused && !waitForModels)
            {
                time+=Time.unscaledDeltaTime*film.Speed;
                if(time>=film.Out)
                {
                    if(loop)Seek(film.In);
                    else {time=film.Out;paused=true;}
                }
                CenterTimeline();
            }
            return true;
        }

        void RenderFilm()
        {
            if(export==null)
            {
                // Screen-resolution preview with the exact framing of the output.
                float scale=Math.Min((float)Screen.width/film.Width,(float)Screen.height/film.Height);
                int w=Math.Max(1,Mathf.RoundToInt(film.Width*scale));
                int h=Math.Max(1,Mathf.RoundToInt(film.Height*scale));
                world.RenderRaid(w,h);
                return;
            }
            if(pending>0 || !export.CanWrite)return;
            world.RenderRaid(film.Width,film.Height);
            export.TryWrite(world.Frame,filmAudio?.Mix(export.Written));
        }
        ShotAudio FilmGun(int actor,out Vector3 position)
        {
            position=default;
            if(actor<0 || actor>=tracks.Length)return null;
            var t=tracks[actor];
            if(t.A==null || t.Model?.Ready!=true || !t.Model.Armed || t.Model.Id!=t.A.ModelId)return null;
            position=t.Position;
            return t.Model.Audio;
        }

        void StartExport()
        {
            if(film.TotalFrames<=0 || export!=null)return;
            paused=true;
            filmDrag=FilmDrag.None;
            if(edited || film.Keys.Count==0)SaveKey();
            if(!saved && !SaveFilm())return;
            resumeAt=time;
            resultFile=null;
            exportStart=Time.unscaledTime;
            try
            {
                filmAudio=withAudio ? sound.CreateFilmAudio(film,shots,indoor,FilmGun) : null;
                export=new FilmExport(film.Width,film.Height,film.Fps,film.TotalFrames,film.Png,filmAudio!=null);
                Seek(film.In);
                Plugin.Log.Note($"FilmMaker export | {film.Width}x{film.Height} fps={film.Fps} frames={film.TotalFrames} png={film.Png}");
            }
            catch(Exception ex){FinishExport(false,ex);}
        }
        void FinishExport(bool cancel,Exception cause=null)
        {
            string error=cause?.GetBaseException().Message ?? export?.Error;
            if(error==null && export?.Finished==true && export.Written==film.TotalFrames)
            {
                resultFile=export.OutputPath;
                result=Path.GetFileName(resultFile);
                if(export.Warning!=null)result+="\n"+export.Warning;
                if(filmAudio?.Missing>0)result+="\n"+Tr("Недоступно звуковых событий   ","Unavailable sound events   ")+filmAudio.Missing;
                Plugin.Log.Note($"FilmMaker complete | frames={export.Written} seconds={Time.unscaledTime-exportStart:F1}");
            }
            else
            {
                resultFile=null;
                result=error ?? Tr("Экспорт отменён","Export cancelled");
                if(!cancel)Plugin.Log.LogWarning("FilmMaker • экспорт",cause ?? new IOException(result));
            }
            export?.Dispose();
            export=null;
            filmAudio=null;
            filmPanel=FilmPanel.Result;
            FilmSeek(resumeAt);
        }
        void ShowFilmFolder()
        {
            try
            {
                var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
                    { UseShellExecute=false };
                start.ArgumentList.Add(FilmExport.Folder);
                using var process=System.Diagnostics.Process.Start(start);
            }
            catch(Exception ex){Plugin.Log.LogWarning("FilmMaker • папка видео",ex);}
        }
    }
}

using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        static readonly Color32 Cyan=new(118,205,217,255);
        static readonly Color32 FilmDark=new(6,12,15,222);
        static readonly Color32 FilmGrid=new(146,183,187,38);
        const float LeftPane=282,RightPane=338;
        float FilmBottom=>H-192;
        Rect Stage=>new(LeftPane+34,108,W-LeftPane-RightPane-68,FilmBottom-156);
        Rect FilmPicture()
        {
            var a=hidden?new Rect(0,0,W,H):Stage;
            float s=Math.Min(a.width/film.Width,a.height/film.Height);
            float w=film.Width*s,h=film.Height*s;
            return new Rect(a.center.x-w*.5f,a.center.y-h*.5f,w,h);
        }
        static string FilmTime(float seconds)=>Clock(seconds)+"."+((int)(seconds*1000)%1000).ToString("000");
        string MountName(FilmMount mount)=>mount switch{
            FilmMount.Free=>Tr("Свободная","Free"),FilmMount.Body=>Tr("Боец","Body"),
            FilmMount.Eyes=>Tr("От лица","POV"),_=>Tr("Оружие","Weapon")};
        string EaseName(FilmCurve curve)=>curve switch{
            FilmCurve.Smooth=>Tr("Плавно","Smooth"),FilmCurve.Linear=>Tr("Линейно","Linear"),_=>Tr("Склейка","Cut")};

        bool FilmHot(Rect r)=>r.Contains(pointer) && filmDrag==FilmDrag.None;
        bool FilmClick(Rect r,int button=0)
        {
            var ev=Event.current;
            if(!FilmHot(r) || ev.type!=EventType.MouseDown || ev.button!=button)return false;
            ev.Use();return true;
        }
        bool KeyButton(Rect r,string title,Glyph icon=Glyph.None,bool active=false,bool enabled=true,string shortcut=null)
        {
            Control(r,icon,title,enabled && FilmHot(r),active?Surface.Solid:Surface.Card,17,enabled,active,shortcut);
            return enabled && FilmClick(r);
        }
        static void FilmBox(Rect r)
        {
            Fill(r,FilmDark);
            Frame(r,Line);
        }
        void DrawFilm()
        {
            var area=FilmPicture();
            Fill(new Rect(0,0,W,H),Color.black);
            if(!hidden)Picture(new Rect(0,0,W,H),Background,Color.white);
            if(world.Frame && Event.current.type==EventType.Repaint)
                GUI.DrawTexture(Pixels(area),world.Frame,ScaleMode.StretchToFill,false);
            if(hidden)return;
            if(export!=null || filmPanel!=FilmPanel.Edit)
            {
                Fill(new Rect(0,0,W,H),new Color(.01f,.025f,.03f,.76f));
                DrawFilmPanel();
                if(!saved && Time.unscaledTime<noticeEnd)
                    Label(20,H-60,W-40,45,notice,19,Red,true,TextAnchor.MiddleCenter);
                return;
            }
            FilmHeader();
            FilmList();
            FilmInspector();
            DrawFilmStage(area);
            FilmTimeline();
            EndFilmDrag();
        }

        void FilmHeader()
        {
            FilmBox(new Rect(0,0,W,55));
            var tab=new Rect(18,10,224,33);
            Tab(tab,Glyph.Camera,"FilmMaker",true,false,true);
            Fill(new Rect(18,53,224,2),Gold);
            Label(255,1,W-1255,52,ArchiveUI.MapName(info.Map)+"    /    "+Clock(info.Duration),19,White,true);
            Label(W-1007,0,205,54,!saved?Tr("Ошибка записи","Save failed"):
                edited ? Tr("Записать ракурс   K","Save view   K") :
                info.HasFilm?Tr("Проект сохранён","Project saved"):Tr("Новый проект","New project"),
                16,!saved?Red:edited?Gold:Muted,false,TextAnchor.MiddleRight);
            if(KeyButton(new Rect(W-782,8,46,38),"",Glyph.Back,enabled:edited || undo.Count>0))UndoFilm(false);
            if(KeyButton(new Rect(W-732,8,46,38),"",Glyph.Next,enabled:redo.Count>0))UndoFilm(true);
            if(KeyButton(new Rect(W-666,8,127,38),Tr("Клавиши","Controls"),shortcut:"F1"))
            {paused=true;filmPanel=FilmPanel.Help;}
            if(KeyButton(new Rect(W-530,8,142,38),"OBS",Glyph.Eye,shortcut:"H"))
            {
                if(edited && film.Keys.Count>0)SaveKey();
                CleanView(true);
                FilmPlay(true);
            }
            if(KeyButton(new Rect(W-379,8,184,38),Tr("ЭКСПОРТ","EXPORT"),Glyph.Camera,true))
            {paused=true;filmPanel=FilmPanel.Output;}
            if(KeyButton(new Rect(W-186,8,168,38),Tr("В архив","Archive"),Glyph.Archive,shortcut:"Esc"))
            {plan=false;FilmBack();}
        }

        int keyScroll;
        bool actorsTab;
        int actorScroll;
        void StarterMove(bool orbit)
        {
            Checkpoint();
            if(!film.StartMove(time,subject,orbit,ResolveFilm))return;
            SaveFilm();
            FilmSeek(film.In);
            railStart=film.In;
            railSpan=film.Out-film.In;
            actorsTab=false;
            NotifyFilm(Tr("Пробел   просмотр     /     Ctrl Z   отмена","Space   preview     /     Ctrl Z   undo"));
        }
        void FilmList()
        {
            var r=new Rect(18,71,LeftPane,FilmBottom-71);
            FilmBox(r);
            float x=r.x+10,y=r.y+11,w=r.width-20;
            if(KeyButton(new Rect(x,y,129,36),Tr("Ключи  ","Keys  ")+film.Keys.Count,Glyph.Diamond,!actorsTab))actorsTab=false;
            if(KeyButton(new Rect(x+133,y,129,36),Tr("Бойцы  ","Actors  ")+visible.Count,Glyph.People,actorsTab))actorsTab=true;
            var list=new Rect(x,y+47,w,r.height-127);
            const float stride=63;
            int rows=(int)(list.height/stride);
            int count=actorsTab?visible.Count:film.Keys.Count;
            int first=actorsTab?actorScroll:keyScroll;
            var ev=Event.current;
            if(FilmHot(list) && ev.type==EventType.ScrollWheel)
            {
                first+=ev.delta.y>0 ? 2 : -2;
                ev.Use();
            }
            first=Math.Clamp(first,0,Math.Max(0,count-rows));
            if(actorsTab)actorScroll=first;else keyScroll=first;
            if(count==0)
            {
                Icon(actorsTab?Glyph.People:Glyph.Diamond,list.center.x-17,list.center.y-136,34,Sand);
                Label(x+14,list.center.y-89,w-28,118,actorsTab?Tr("В кадре никого нет","No actors here"):
                    Tr("Выберите ракурс и нажмите K. Перемотайте рейд, передвиньте камеру и поставьте второй ключ.",
                        "Frame your shot and press K. Seek ahead, move the camera and set another key."),
                    18,Muted,false,TextAnchor.UpperCenter,true);
                if(!actorsTab)
                {
                    bool available=time>=film.In && film.Out-time>=.2f && visible.Contains(subject);
                    Label(x,list.center.y+35,w,29,Tr("БЫСТРЫЙ СТАРТ","QUICK START"),15,Sand,true,TextAnchor.MiddleCenter);
                    if(KeyButton(new Rect(x+8,list.center.y+74,w-16,38),Tr("Облёт бойца    ·    5 с","Orbit    ·    5 s"),Glyph.Camera,enabled:available))StarterMove(true);
                    if(KeyButton(new Rect(x+8,list.center.y+119,w-16,38),Tr("Наезд    ·    3 с","Push in    ·    3 s"),Glyph.Camera,enabled:available))StarterMove(false);
                }
            }
            int current=film.Find(time);
            for(int i=first;i<Math.Min(count,first+rows);i++)
            {
                var row=new Rect(x,list.y+(i-first)*stride,w-5,stride-3);
                bool active=actorsTab?visible[i]==subject:current==i;
                Fill(row,active?new Color32(59,71,73,230):FilmHot(row)?new Color32(47,56,60,220):new Color32(26,32,35,194));
                if(active)Frame(row,Gold);
                if(actorsTab)
                {
                    int id=visible[i];
                    var who=info.Actors[id];
                    Icon(tracks[id].A.Alive?Glyph.Person:Glyph.Skull,x+9,row.center.y,21,active?Gold:Sand);
                    Label(x+43,row.y+3,199,28,who.Name,18,White,true);
                    Label(x+43,row.y+29,199,25,Language.Saved(who.Side)+"    /    "+Vector3.Distance(tracks[id].Eye,Lens.position).ToString("0.#")+Tr(" м"," m"),15,Muted);
                    if(FilmClick(row)){subject=id;SetMount(FilmMount.Body);}
                }
                else
                {
                    var k=film.Keys[i];
                    Label(x+9,row.y,38,row.height,(i+1).ToString("00"),17,active?Gold:Sand,true);
                    Label(x+49,row.y+2,142,29,FilmTime(k.Time),17,White,true);
                    Label(x+176,row.y+2,70,29,k.Fov.ToString("0.#")+"°",17,Cyan,false,TextAnchor.MiddleRight);
                    Label(x+49,row.y+29,193,25,MountName(k.Mount)+"    /    "+EaseName(k.Curve),15,Muted);
                    if(FilmClick(row))FilmSeek(k.Time);
                }
            }
            if(count>rows)Fill(new Rect(list.xMax-3,list.y+first*list.height/count,3,list.height*rows/count),Sand);
            float bottom=r.yMax-56;
            if(actorsTab)
            {
                if(KeyButton(new Rect(x,bottom,w,43),Tr("Мой боец","My character"),Glyph.Person,enabled:visible.Contains(info.LocalActor)))
                {subject=info.LocalActor;SetMount(FilmMount.Body);}
            }
            else
            {
                if(KeyButton(new Rect(x,bottom,w-53,43),current>=0?Tr("Обновить","Update"):Tr("Добавить ключ","Add key"),
                    Glyph.Diamond,true,shortcut:"K"))SaveKey();
                if(KeyButton(new Rect(x+w-47,bottom,47,43),"",Glyph.Delete,enabled:current>=0))RemoveKey();
            }
        }

        void FilmInspector()
        {
            var r=new Rect(W-RightPane-18,71,RightPane,FilmBottom-71);
            FilmBox(r);
            float x=r.x+14,y=r.y+8,w=r.width-28;
            var k=draft ?? shotCamera;
            Label(x,y,w,31,Tr("КАМЕРА","CAMERA"),18,Sand,true);
            Label(x+110,y,w-110,31,FilmTime(time),18,White,true,TextAnchor.MiddleRight);
            y+=38;
            if(KeyButton(new Rect(x,y,36,35),"",Glyph.Back,enabled:visible.Count>0))StepSubject(-1);
            Label(x+43,y,w-86,35,info.Actors[subject]?.Name,17,visible.Contains(subject)?White:Red,false,TextAnchor.MiddleCenter);
            if(KeyButton(new Rect(x+w-36,y,36,35),"",Glyph.Next,enabled:visible.Count>0))StepSubject(1);
            y+=41;
            for(int i=0;i<4;i++)
            {
                var mount=(FilmMount)i;
                if(KeyButton(new Rect(x+i%2*(w/2+2),y+i/2*38,w/2-2,34),MountName(mount),Glyph.None,
                    k.Mount==mount,Anchor(mount,subject,out _,out _)))SetMount(mount);
            }
            y+=85;
            Fill(new Rect(x,y,w,1),Line);
            y+=8;
            var edit=k;
            int index=film.Find(time);
            if(draft==null && index>=0)edit=film.Keys[index];
            else if(draft==null)edit=LocalCamera(k,k.Mount,k.Actor);
            float stride=Math.Min(64,(r.height-332)/4);
            FilmSlider(x,y,w,Tr("Поле зрения","Field of view"),FilmDrag.Fov,edit.Fov,10,120);
            FilmSlider(x,y+stride,w,Tr("Поворот","Yaw"),FilmDrag.Yaw,Signed(edit.Yaw),-180,180);
            FilmSlider(x,y+stride*2,w,Tr("Наклон","Pitch"),FilmDrag.Pitch,Signed(edit.Pitch),-89,89);
            FilmSlider(x,y+stride*3,w,Tr("Крен","Roll"),FilmDrag.Roll,Signed(edit.Roll),-180,180);
            y+=stride*4;
            if(KeyButton(new Rect(x,y,w,34),Tr("Выровнять горизонт","Level horizon")))
                BeginCameraEdit().Roll=0;
            y+=45;
            Fill(new Rect(x,y,w,1),Line);
            Label(x,y+4,w,32,Tr("Переход к следующему ключу","Transition to next key"),17,Sand);
            y+=39;
            for(int i=0;i<3;i++)
            {
                var curve=(FilmCurve)i;
                if(KeyButton(new Rect(x+i*(w+5)/3,y,(w-10)/3,35),EaseName(curve),active:edit.Curve==curve))
                {
                    bool apply=index>=0 && !edited;
                    BeginCameraEdit().Curve=curve;
                    if(apply)SaveKey();
                }
            }
            if(r.yMax-y>87)
                Label(x,y+42,w,40,Tr("Смещение    ","Offset    ")+$"X {edit.Position.X:0.00}    Y {edit.Position.Y:0.00}    Z {edit.Position.Z:0.00}",
                    15,Muted,false,TextAnchor.MiddleCenter);
        }

        void FilmSlider(float x,float y,float w,string name,FilmDrag channel,float value,float min,float max)
        {
            var ev=Event.current;
            var rail=new Rect(x,y+32,w,5);
            var hit=new Rect(x-3,y+22,w+6,25);
            Label(x,y,w-90,23,name,17,White);
            Label(x+w-88,y,88,23,value.ToString("0.#")+"°",17,Gold,true,TextAnchor.MiddleRight);
            Fill(rail,Line);
            float pos=rail.x+rail.width*Mathf.InverseLerp(min,max,value);
            Fill(new Rect(x,rail.y,pos-x,5),Sand);
            ArchiveUI.Circle(new Vector2(pos,rail.center.y),filmDrag==channel || FilmHot(hit)?14:11,Gold);
            bool start=FilmClick(hit);
            if(start)filmDrag=channel;
            if(start || filmDrag==channel && ev.type==EventType.MouseDrag)
            {
                float v=Mathf.Round(Mathf.Lerp(min,max,(pointer.x-rail.x)/rail.width)*10)/10;
                var edit=BeginCameraEdit();
                switch(channel)
                {
                    case FilmDrag.Fov: edit.Fov=v;break;
                    case FilmDrag.Yaw: edit.Yaw=v;break;
                    case FilmDrag.Pitch: edit.Pitch=v;break;
                    case FilmDrag.Roll: edit.Roll=v;break;
                }
                if(!start)ev.Use();
            }
        }
    }
}

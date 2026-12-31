using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class Viewer
    {
        float railStart,railSpan,dragTime;
        readonly float[] filmRates={.1f,.25f,.5f,.75f,1,1.5f,2,4};
        void CenterTimeline()
        {
            if(time<railStart || time>railStart+railSpan)
                railStart=Mathf.Clamp(time-railSpan*.35f,0,Math.Max(0,info.Duration-railSpan));
        }
        void EndFilmDrag()
        {
            if(filmDrag==FilmDrag.None)return;
            var ev=Event.current;
            if(ev.type!=EventType.MouseUp && Input.GetMouseButton(0))return;
            if(filmDrag is FilmDrag.Retime or FilmDrag.MapKey && keyMoved)
            {
                if(filmDrag==FilmDrag.Retime)
                {
                    var k=film.Keys[movingKey];
                    RememberWorld(k,ResolveFilm(k));
                }
                SaveFilm();
            }
            filmDrag=FilmDrag.None;
            keyMoved=seekDrag=false;
            if(ev.type==EventType.MouseUp)ev.Use();
        }
        void FilmTimeline()
        {
            float y=FilmBottom+12;
            FilmBox(new Rect(18,y,W-36,165));
            float left=162,width=W-left-43;
            var ruler=new Rect(left,y+4,width,98);
            float At(float t)=>ruler.x+width*(t-railStart)/railSpan;
            float From(float x)=>Mathf.Clamp(railStart+railSpan*Mathf.Clamp01((x-left)/width),0,info.Duration);
            void Zoom(float factor,float center)
            {
                float u=Mathf.Clamp01((center-railStart)/railSpan);
                float duration=Math.Max(.01f,info.Duration);
                railSpan=Mathf.Clamp(railSpan*factor,Math.Min(duration,.5f),duration);
                railStart=Mathf.Clamp(center-railSpan*u,0,duration-railSpan);
            }
            var ev=Event.current;
            if(FilmHot(ruler) && ev.type==EventType.ScrollWheel)
            {
                Zoom(ev.delta.y<0?.65f:1/.65f,From(pointer.x));
                ev.Use();
            }
            if(KeyButton(new Rect(31,y+10,33,30),"",Glyph.Minus))Zoom(1.5f,time);
            if(KeyButton(new Rect(68,y+10,33,30),"",Glyph.Plus))Zoom(.66f,time);
            if(KeyButton(new Rect(105,y+10,43,30),Tr("Всё","Fit"))){railSpan=Math.Max(.01f,info.Duration);railStart=0;}
            Label(32,y+44,126,25,Tr("События","Events"),16,Muted);
            Label(32,y+73,126,25,Tr("Камера","Camera"),16,Sand,true);
            Fill(new Rect(left,y+43,width,26),new Color32(21,27,30,255));
            Fill(new Rect(left,y+71,width,30),new Color32(26,35,38,255));
            float a=Math.Max(left,At(film.In)),b=Math.Min(ruler.xMax,At(film.Out));
            if(b>a)
            {
                Fill(new Rect(a,y+38,b-a,63),new Color32(205,195,139,22));
                Fill(new Rect(a,y+38,b-a,3),Sand);
                if(film.In>=railStart)Fill(new Rect(a,y+38,3,63),Gold);
                if(film.Out<=railStart+railSpan)Fill(new Rect(b-3,y+38,3,63),Gold);
            }
            float unit=Mathf.Pow(10,Mathf.Ceil(Mathf.Log10(118*railSpan/width)));
            if(unit*width/railSpan>620)unit/=5;
            else if(unit*width/railSpan>260)unit/=2;
            int first=Mathf.CeilToInt(railStart/unit);
            for(int i=first;i<first+80;i++)
            {
                float value=i*unit,x=At(value);
                if(x>ruler.xMax)break;
                Fill(new Rect(x,y+30,1,71),Line);
                if(x<=ruler.xMax-90)Label(x+4,y+3,122,26,unit<1?FilmTime(value):Clock(value),15,Muted);
            }
            int nearKey=-1;
            float best=13;
            for(int i=0;i<film.Keys.Count;i++)
            {
                var k=film.Keys[i];
                float x=At(k.Time);
                if(x<left)continue;
                if(x>ruler.xMax)break;
                float d=Mathf.Abs(x-pointer.x);
                if(d<best && pointer.y>=y+70 && pointer.y<y+103){best=d;nearKey=i;}
                bool active=Math.Abs(time-k.Time)<=.001f;
                Icon(Glyph.Diamond,x-10,y+86,20,active?Gold:k.Curve==FilmCurve.Cut?Red:Cyan);
            }
            int kill=-1;
            best=10;
            for(int i=0;i<info.Kills.Count;i++)
            {
                float x=At(info.Kills[i].Time);
                if(x<left)continue;
                if(x>ruler.xMax)break;
                float d=Mathf.Abs(x-pointer.x);
                if(d<best && pointer.y>=y+42 && pointer.y<y+70){best=d;kill=i;}
                Icon(Glyph.Skull,x-8,y+56,16,kill==i?White:Red);
            }
            float marker=At(time);
            if(marker>=left && marker<=ruler.xMax)
            {
                Fill(new Rect(marker-1,y+26,2,78),Gold);
                Fill(new Rect(marker-5,y+24,10,6),Gold);
            }
            if(FilmHot(ruler) || filmDrag is FilmDrag.Seek or FilmDrag.Retime)
            {
                string text=kill>=0?FilmTime(info.Kills[kill].Time)+"   /   "+info.Kills[kill].Name:
                    nearKey>=0?"#"+(nearKey+1)+"    "+FilmTime(film.Keys[nearKey].Time):
                    FilmTime(filmDrag==FilmDrag.Retime?time:From(pointer.x));
                if(ev.type==EventType.Repaint)
                {
                    float w=Math.Min(395,Width(text,16)+32);
                    var hint=new Rect(Mathf.Clamp(pointer.x-w/2,left,ruler.xMax-w),y-37,w,34);
                    Box(hint,Surface.Modal);
                    Text(hint,text,16,Gold,TextAnchor.MiddleCenter);
                }
            }
            if(FilmClick(ruler))
            {
                dragMouse=pointer;
                if(nearKey>=0)
                {
                    movingKey=nearKey;
                    dragTime=film.Keys[nearKey].Time;
                    FilmSeek(dragTime);
                    filmDrag=FilmDrag.Retime;
                    keyMoved=false;
                }
                else if(kill>=0)FilmSeek(info.Kills[kill].Time);
                else if(pointer.y>=y+71)
                {
                    dragTime=railStart;
                    filmDrag=FilmDrag.Pan;
                }
                else
                {
                    filmDrag=FilmDrag.Seek;
                    seekDrag=true;
                    FilmSeek(From(pointer.x));
                }
            }
            if(ev.type==EventType.MouseDrag)
            {
                float delta=(pointer.x-dragMouse.x)*railSpan/width;
                if(filmDrag==FilmDrag.Seek){FilmSeek(From(pointer.x));ev.Use();}
                if(filmDrag==FilmDrag.Pan)
                {
                    railStart=Mathf.Clamp(dragTime-delta,0,Math.Max(0,info.Duration-railSpan));
                    ev.Use();
                }
                if(filmDrag==FilmDrag.Retime && (keyMoved || Mathf.Abs(pointer.x-dragMouse.x)>=3))
                {
                    float lo=movingKey>0?film.Keys[movingKey-1].Time+.002f:0;
                    float hi=movingKey+1<film.Keys.Count?film.Keys[movingKey+1].Time-.002f:info.Duration;
                    if(lo<=hi)
                    {
                        if(!keyMoved){Checkpoint();keyMoved=true;}
                        float target=Mathf.Clamp(dragTime+delta,lo,hi);
                        film.Keys[movingKey].Time=target;
                        seekDrag=true;
                        FilmSeek(target);
                    }
                    ev.Use();
                }
            }
            FilmTransport(y+113);
        }

        void FilmTransport(float y)
        {
            if(KeyButton(new Rect(31,y,117,40),paused?Tr("Пуск","Play"):Tr("Пауза","Pause"),paused?Glyph.Play:Glyph.Pause,true))FilmPlay();
            if(KeyButton(new Rect(161,y,41,40),"",Glyph.Back))NextKey(false);
            if(KeyButton(new Rect(206,y,41,40),"",Glyph.Next))NextKey(true);
            Label(260,y,150,40,FilmTime(time),21,Gold,true);
            if(KeyButton(new Rect(412,y,145,40),FilmTime(film.In),shortcut:"I"))SetLimit(false);
            if(KeyButton(new Rect(562,y,145,40),FilmTime(film.Out),shortcut:"O"))SetLimit(true);
            if(KeyButton(new Rect(713,y,126,40),Tr("Весь рейд","Full raid")))
            {Checkpoint();film.In=0;film.Out=info.Duration;SaveFilm();}
            if(KeyButton(new Rect(849,y,99,40),film.Speed.ToString("0.##")+"×",Glyph.Down))
            {
                Checkpoint();
                film.Speed=filmRates[(Array.IndexOf(filmRates,film.Speed)+1)%filmRates.Length];
                SaveFilm();
            }
            if(KeyButton(new Rect(954,y,108,40),Tr("Повтор","Loop"),active:loop))loop=!loop;
            if(KeyButton(new Rect(1069,y,45,40),"",sound.Muted?Glyph.Silent:Glyph.Sound))sound.Muted=!sound.Muted;
            Label(1124,y,W-1386,40,Tr("Ролик   ","Clip   ")+FilmTime((film.Out-film.In)/film.Speed),17,Sand,false,TextAnchor.MiddleCenter);
            if(KeyButton(new Rect(W-252,y,105,40),Tr("В начало","Go to In")))FilmSeek(film.In);
            if(KeyButton(new Rect(W-141,y,108,40),Tr("В конец","Go to Out")))FilmSeek(film.Out);
        }
    }
}

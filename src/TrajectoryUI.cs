using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    // Grenade paths are drawn over the picture, so walls never hide a throw.
    internal sealed partial class Viewer
    {
        const float Linger=4;

        static Color GrenadeTint(Burst kind) => kind switch
        {
            Burst.Frag => new Color32(255,126,72,255),
            Burst.Flash => new Color32(170,220,255,255),
            Burst.Smoke => new Color32(150,224,176,255),
            _ => Gold
        };
        static string GrenadeName(Burst kind) => kind switch
        {
            Burst.Frag => Language.Pick("ОСКОЛОЧНАЯ", "FRAG"),
            Burst.Flash => Language.Pick("СВЕТОШУМОВАЯ", "FLASH"),
            Burst.Smoke => Language.Pick("ДЫМОВАЯ", "SMOKE"),
            _ => Language.Pick("ГРАНАТА", "GRENADE")
        };
        static Color Alpha(Color color,float alpha) { color.a*=alpha; return color; }

        // Screen point in interface units. False when behind the camera.
        bool Project(Vector3 world3,out Vector2 point)
        {
            var p=Cam.WorldToScreenPoint(world3);
            point=new Vector2(p.x/Scale,H-p.y/Scale);
            return p.z>.1f;
        }

        static void Segment(Vector2 start,Vector2 end,float width,Color tint)
        {
            var delta=end-start;
            float length=delta.magnitude;
            if(length<.5f || length>4000)return;
            var saved=GUI.matrix;
            try
            {
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,start*Scale);
                Fill(new Rect(start.x,start.y-width/2,length,width),tint);
            }
            finally { GUI.matrix=saved; }
        }

        static void Disc(Vector2 center,float size,Color tint,float border=0) =>
            GUI.DrawTexture(Pixels(new Rect(center.x-size/2,center.y-size/2,size,size)),Texture2D.whiteTexture,
                ScaleMode.StretchToFill,true,0,tint,border*Scale,size*Scale/2);

        // A circle lying on the floor, so it reads as a place in the world.
        void Ring(Vector3 center,float radius,Color tint,float width)
        {
            const int steps=32;
            bool had=Project(center+new Vector3(radius,0,0),out var last);
            for(int i=1;i<=steps;i++)
            {
                float a=i*Mathf.PI*2/steps;
                bool has=Project(center+new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius),out var next);
                if(had && has)Segment(last,next,width,tint);
                had=has;last=next;
            }
        }

        void Trajectories()
        {
            if(!settings.Trajectories.Value || objects==null || Event.current.type!=EventType.Repaint)return;
            foreach(var f in objects.Flights)
            {
                if(f.Points.Count<2 || time<f.Start)continue;
                float linger=f.Detonated ? Math.Max(Linger,f.EffectLife) : Linger;
                if(time>f.End+linger)continue;
                Trajectory(f,Mathf.Clamp01((f.End+linger-time)/1.2f));
            }
        }

        void Trajectory(Flight f,float fade)
        {
            var tint=GrenadeTint(f.Kind);
            var points=f.Points;
            int step=Math.Max(1,points.Count/90);
            float travelled=0,total=0,apex=points[0].Position.y;
            var previous=points[0];
            bool had=Project(previous.Position,out var last);
            var head=last;
            int drawn=0;
            for(int i=step;previous.Time<f.End;i+=step)
            {
                var next=points[Math.Min(i,points.Count-1)];
                bool has=Project(next.Position,out var screen);
                float length=Vector3.Distance(previous.Position,next.Position);
                total+=length;
                apex=Math.Max(apex,next.Position.y);
                if(had && has)
                {
                    if(previous.Time>=time)
                    {
                        // Where it is going to go: a faint dashed line.
                        if((drawn&1)==0)Segment(last,screen,1.6f,Alpha(tint,.4f*fade));
                    }
                    else
                    {
                        var end=screen;
                        if(next.Time>time)
                        {
                            float part=Mathf.InverseLerp(previous.Time,next.Time,time);
                            end=Vector2.Lerp(last,screen,part);
                            head=end;
                            length*=part;
                            if((drawn&1)==0)Segment(end,screen,1.6f,Alpha(tint,.4f*fade));
                        }
                        else head=screen;
                        // Older parts of the trail thin out behind the grenade.
                        float age=Mathf.Clamp01((time-next.Time)/2.5f), strength=Mathf.Lerp(1,.5f,age)*fade;
                        Segment(last,end,9,Alpha(tint,.16f*strength));
                        Segment(last,end,Mathf.Lerp(3.4f,2,age),Alpha(tint,strength));
                        travelled+=length;
                    }
                }
                previous=next;had=has;last=screen;drawn++;
            }

            if(Project(points[0].Position,out var origin))
            {
                Disc(origin,11,Alpha(tint,fade),2);
                Disc(origin,4,Alpha(White,fade));
            }
            var landing=points[points.Count-1].Position;
            bool flying=time<f.End;
            float pulse=.5f+.5f*Mathf.Sin(Time.unscaledTime*7);
            if(flying)
            {
                Ring(landing,.55f+.12f*pulse,Alpha(tint,.85f),2);
                Ring(landing,.2f,Alpha(tint,.5f),1.5f);
                Disc(head,20+5*pulse,Alpha(tint,.35f));
                Disc(head,9,White);
            }
            else if(f.Detonated)
            {
                float age=time-f.End;
                if(f.Kind==Burst.Smoke)
                {
                    Ring(landing,Mathf.Min(4,age*2),Alpha(tint,.8f*fade),2.5f);
                }
                else
                {
                    float wave=Mathf.Clamp01(age/.6f);
                    if(wave<1)
                    {
                        Ring(landing,7*(1-(1-wave)*(1-wave)),Alpha(tint,1-wave),5*(1-wave)+1);
                        if(Project(landing,out var flash))Disc(flash,70*wave+12,Alpha(tint,.5f*(1-wave)));
                    }
                    Ring(landing,.55f,Alpha(tint,.7f*fade),2);
                }
            }

            if(!Project(flying ? f.Points[0].Position : landing,out var at))return;
            if(flying)at=head;
            string title=GrenadeName(f.Kind), detail;
            if(flying)
                detail=(f.Detonated ? Language.Pick("взрыв через ", "blows in ")+(f.End-time).ToString("0.0") : (time-f.Start).ToString("0.0"))+Language.Pick(" с", " s");
            else
                detail=total.ToString("0")+Language.Pick(" м  ·  дуга ", " m  ·  apex ")+(apex-points[0].Position.y).ToString("0.0")+
                    Language.Pick(" м  ·  ", " m  ·  ")+(f.End-f.Start).ToString("0.0")+Language.Pick(" с", " s");
            float width=Math.Max(Width(title,14,true),Width(detail,13))+22;
            var card=new Rect(at.x+18,at.y-52,width,40);
            Fill(card,Alpha(new Color32(6,9,11,215),fade));
            Fill(new Rect(card.x,card.y,3,card.height),Alpha(tint,fade));
            Label(card.x+11,card.y+3,width-14,18,title,14,Alpha(tint,fade),true);
            Label(card.x+11,card.y+21,width-14,16,detail,13,Alpha(White,fade));
            Segment(at,new Vector2(card.x,card.yMax),1.2f,Alpha(tint,.6f*fade));
        }
    }
}

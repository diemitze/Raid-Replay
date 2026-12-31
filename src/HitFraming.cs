using System;
using System.Collections.Generic;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace RaidReplay
{
    // Test the recorded poses against the isolated map without rendering trial frames.
    internal static class HitFraming
    {
        internal const float FieldOfView = 42;
        const float Rad = MathF.PI/180;
        internal static float Left(float width) => Math.Clamp(width*.229f,372,438);
        internal static float Right(float width) => Math.Clamp(width*.20f,318,375);
        static V Vec(Vector3 p) => new V(p.x,p.y,p.z);

        internal readonly struct Box
        {
            readonly V min, max;
            internal Box(Vector3 lo,Vector3 hi) { min=Vec(lo); max=Vec(hi); }

            internal bool Near(V point,float range) =>
                V.DistanceSquared(point,V.Clamp(point,min,max))<=range*range;

            // Room-sized collision meshes can contain both ends of a ray.
            internal bool Intersects(V point,V inverse,bool includeInside=true)
            {
                V a=(min-point)*inverse, b=(max-point)*inverse;
                V lo=V.Min(a,b), hi=V.Max(a,b);
                float enter=Math.Max(lo.X,Math.Max(lo.Y,lo.Z));
                float exit=Math.Min(hi.X,Math.Min(hi.Y,hi.Z));
                return (includeInside || enter>0) && enter<1 && exit>=Math.Max(0,enter);
            }
            internal bool Blocks(V point,V inverse) => Intersects(point,inverse,false);
        }

        internal readonly struct View
        {
            internal readonly float Yaw, Pitch, Distance, Fov;
            internal readonly V Pivot, Eye;
            internal readonly bool Pair;
            internal View(float yaw,float pitch,float distance,V pivot,V forward,bool pair,float fov)
            {
                Yaw=yaw; Pitch=pitch; Distance=distance; Pivot=pivot;
                Eye=pivot-forward*distance;
                Pair=pair;
                Fov=fov;
            }
        }

        static bool Valid(Pose p,int index)
        {
            if (p?.BonePositions == null || index>=p.BonePositions.Length) return false;
            return V.DistanceSquared(Vec(p.Position),Vec(p.BonePositions[index])) is > .000001f and < 16;
        }

        internal static Vector3 Center(Pose p)
        {
            if (!Valid(p,6)) throw new InvalidOperationException("Нет положения головы");
            V min=Vec(p.BonePositions[6]), max=min;
            for (int i=0;i<29;i++) if (Valid(p,i))
            {
                V bone=Vec(p.BonePositions[i]);
                min=V.Min(min,bone);
                max=V.Max(max,bone);
            }
            V c=(min+max)*.5f;
            return new Vector3 { x=c.X, y=c.Y+.055f, z=c.Z };
        }

        internal static V Inverse(V v)
        {
            static float Inv(float n) => MathF.Abs(n)<.000001f ? 1e6f : 1/n;
            return new V(Inv(v.X),Inv(v.Y),Inv(v.Z));
        }

        static bool Blocked(List<Box> boxes,V point,V eye)
        {
            if (boxes==null || boxes.Count==0) return false;
            var inverse=Inverse(eye-point);
            foreach (var box in boxes) if (box.Blocks(point,inverse)) return true;
            return false;
        }

        internal static View Choose(Pose victim,Pose shooter,Vector3? impact,float fallbackYaw,float fallbackPitch,
            float width,float height,List<Box> boxes,Func<V,V,bool> wall=null)
        {
            V center=Vec(Center(victim)), head=Vec(victim.BonePositions[6]);
            V hit=impact.HasValue ? Vec(impact.Value) : center;
            V chest=Valid(victim,4) ? Vec(victim.BonePositions[4]) : center;
            float free=width/2-Math.Max(Left(width)+48,Right(width)+42);
            float labels=Math.Clamp((free-300)*.6f,0,110);
            float slopeX=2*Math.Max(1,free-labels)/height;
            float slopeY=Math.Max(.3f,1-202/height);
            View best=default;
            float bestScore=float.PositiveInfinity;
            bool Solid(V point,V eye) => wall!=null ? wall(point,eye) : Blocked(boxes,point,eye);

            void TryAngle(float yaw,float pitch,bool pair,float preference,float fov=FieldOfView)
            {
                float tan=MathF.Tan(fov*.5f*Rad);
                float horizontal=tan*slopeX,vertical=tan*slopeY;
                pitch=Math.Clamp(pitch,-85,85);
                var (sy,cy)=MathF.SinCos(yaw*Rad);
                var (sp,cp)=MathF.SinCos(pitch*Rad);
                V forward=new V(sy*cp,-sp,cy*cp), right=new V(cy,0,-sy), up=V.Cross(forward,right);
                float minX=float.PositiveInfinity,minY=minX,maxX=-minX,maxY=-minX;
                // At depth z a point has an additional z*tan(FOV/2) of room.
                // Solve the X/Y inequalities together for the nearest valid lens.
                void Include(V point,float padX,float padY)
                {
                    V delta=point-center;
                    float x=V.Dot(right,delta), y=V.Dot(up,delta), z=V.Dot(forward,delta);
                    minX=Math.Min(minX,x-padX+z*horizontal);
                    maxX=Math.Max(maxX,x+padX-z*horizontal);
                    minY=Math.Min(minY,y-padY+z*vertical);
                    maxY=Math.Max(maxY,y+padY-z*vertical);
                }
                void Body(Pose p)
                {
                    for (int i=0;i<29;i++)
                        if (Valid(p,i)) Include(Vec(p.BonePositions[i]),.20f,i==6 ? .20f : .115f);
                }
                Body(victim);
                Include(hit,.12f,.12f);
                if (pair) Body(shooter);
                float distance=Math.Max(1.35f,Math.Max((maxX-minX)/(2*horizontal),(maxY-minY)/(2*vertical)));
                V offset=right*((maxX+minX)*.5f)+up*((maxY+minY)*.5f);
                if (pair && (distance>HitFog.MaxZoomDistance || offset.LengthSquared()>4)) return;
                distance=Math.Min(distance,HitFog.MaxZoomDistance);
                var view=new View(yaw,pitch,distance,center+offset,forward,pair,fov);
                float score=preference+distance*.45f;
                if (score>=bestScore) return;
                // A view through a wall is invalid, regardless of pair composition.
                if (Solid(hit,view.Eye) || Solid(chest,view.Eye)) return;
                if (Solid(head,view.Eye)) score+=60;
                if (wall!=null)
                {
                    if (Blocked(boxes,hit,view.Eye)) score+=12;
                    if (Blocked(boxes,chest,view.Eye)) score+=6;
                    if (Solid(chest,view.Eye+right*.13f) || Solid(chest,view.Eye-right*.13f)) score+=30;
                }
                if (pair)
                {
                    V otherHead=Vec(shooter.BonePositions[6]);
                    if (Blocked(boxes,otherHead,view.Eye)) score+=10;
                    if (Valid(shooter,4) && Blocked(boxes,Vec(shooter.BonePositions[4]),view.Eye)) score+=8;
                    // Keep the two heads visually distinct even in a tight melee.
                    float Across(V p) => V.Dot(p-view.Eye,right)/Math.Max(.01f,V.Dot(p-view.Eye,forward));
                    if (Math.Abs(Across(otherHead)-Across(head))<horizontal*.36f) score+=4;
                }
                if (score<bestScore) { bestScore=score; best=view; }
            }

            if (Valid(shooter,6))
            {
                V delta=Vec(Center(shooter))-center;
                float length=delta.Length();
                if (length>.08f)
                {
                    V axis=delta/length;
                    V side=V.Cross(V.UnitY,axis);
                    side=side.LengthSquared()<.0001f ? V.UnitX : V.Normalize(side);
                    // Broadside for close hits. For long shots keep the victim large
                    // and put the shooter farther back, just off the trajectory.
                    float angle=MathF.Asin(Math.Min(1, MathF.Tan(FieldOfView*.5f*Rad)*slopeX*(.78f+3.9f/length)));
                    void TrySides(float factor,float lift,float cost,float fov=FieldOfView)
                    {
                        float turn=angle*factor;
                        for (int sign=-1;sign<=1;sign+=2)
                        {
                            V dir=axis*MathF.Cos(turn)+side*(sign*MathF.Sin(turn));
                            float yaw=MathF.Atan2(dir.X,dir.Z)/Rad;
                            float pitch=-MathF.Asin(Math.Clamp(dir.Y,-1,1))/Rad;
                            TryAngle(yaw,pitch+lift,true,cost,fov);
                        }
                    }
                    TrySides(1,5,0);
                    TrySides(.76f,3,.75f);
                    TrySides(1.12f,12,1);
                    TrySides(.88f,24,2);
                    TrySides(.63f,-4,2.5f);
                    // Only look over cover if the normal side views are blocked.
                    if (bestScore>=8)
                    {
                        TrySides(1.40f,16,3);
                        TrySides(1.25f,38,4);
                        TrySides(.80f,42,5);
                        TrySides(1.6f,26,6);
                        TrySides(.42f,50,7);
                        TrySides(1.1f,58,8);
                    }
                    // A shorter camera arm can fit between the target and a wall.
                    if (bestScore>=12)
                    {
                        TrySides(1,5,8,62);
                        TrySides(.65f,10,9,62);
                        TrySides(1.35f,15,10,62);
                        TrySides(.85f,5,11,76);
                        TrySides(1.25f,22,12,76);
                        // On long sight lines use the extra horizontal space
                        // to move around columns beside the victim.
                        if (length>4 && bestScore>=12)
                        {
                            TrySides(2.1f,0,13,70);
                            TrySides(2.1f,8,14,70);
                            TrySides(1.85f,15,15,70);
                            TrySides(1.6f,20,16,70);
                        }
                    }
                }
            }
            // No second pose, unusable geometry, or all views obstruct the impact.
            if (best.Distance==0 || bestScore>=30)
            {
                float penalty=best.Pair ? 20 : 0;
                TryAngle(fallbackYaw,fallbackPitch,false,penalty);
                for(int i=0;i<12 && bestScore>penalty+3;i++)
                {
                    float yaw=fallbackYaw+i*30;
                    TryAngle(yaw,7,false,penalty+1);
                    TryAngle(yaw,15,false,penalty+4,65);
                    TryAngle(yaw,40,false,penalty+6,76);
                }
            }
            if (best.Distance==0)
            {
                // In a narrow recess even a full-body portrait may be impossible.
                // Move in on the impact instead of parking beyond the obstacle.
                foreach (float d in new[] {1.15f,.8f,.55f,.45f})
                for (int i=0;i<12;i++)
                {
                    float yaw=fallbackYaw+i*30;
                    var (sy,cy)=MathF.SinCos(yaw*Rad);
                    var close=new View(yaw,0,d,hit,new V(sy,0,cy),false,70);
                    if (!Solid(hit,close.Eye) && !Solid(center,close.Eye)) return close;
                }
                // The recorded impact may itself be inside cover.
                for (int i=0;i<12;i++)
                {
                    float yaw=fallbackYaw+i*30;
                    var (sy,cy)=MathF.SinCos(yaw*Rad);
                    var close=new View(yaw,0,.65f,chest,new V(sy,0,cy),false,70);
                    if (!Solid(chest,close.Eye)) return close;
                }
                var (sin,cos)=MathF.SinCos(fallbackYaw*Rad);
                return new View(fallbackYaw,0,.45f,center,new V(sin,0,cos),false,70);
            }
            return best;
        }
    }
}

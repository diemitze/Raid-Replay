using System;
using System.Collections.Generic;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;
using UnityEngine;

namespace RaidReplay
{
    // One clip period in EFT 48982, including root travel in metres. Only the
    // recorded trajectory moves the actor, so this travel drives playback time.
    internal static class Locomotion
    {
        internal const int Count=46;
        internal static string Name(int id)
        {
            int sector=id%8;
            int angle=id>=40 ? ((id-40)%3) switch { 1=>20, 2=>340, _=>0 }
                : id/8==1 && sector==1 ? 40 : id/8==1 && sector==7 ? 320 : sector*45;
            string prefix=(id/8) switch
            {
                0=>"walk_aim_slow_",1=>"walk_aim_",2=>"run_aim_",
                3=>"crouch_aim_",4=>"crouch_run_aim_",_=>id<43?"sprint_slow_":"sprint_"
            };
            return prefix+angle;
        }
        internal static float Travel(int id)=>(id/8) switch
        {0=>2.56f,1=>4,2=>5.376f,3=>3.15f,4=>4,_=>id<43?6:7.44f};
        internal static int Select(float angle,float speed,bool crouch,bool sprint)
        {
            int sector=((int)MathF.Round(angle/45)+8)%8;
            if(crouch)return (speed<2.1f?24:32)+sector;
            if((speed>=4.2f || (sprint && speed>3)) && MathF.Abs(angle)<=35)
                return (speed<5.6f?40:43)+(angle>10?1:angle< -10?2:0);
            return (speed<2?0:speed<2.95f?8:16)+sector;
        }
    }

    // Local transforms sampled by Unity. No game objects survive in this cache.
    internal sealed class ClipCycle
    {
        internal static readonly int[] Bones={0,1,2,3,13,14,15,16,17,24,25,26,27,28};
        internal static readonly int[] Parent={-1,0,1,2,0,4,5,6,7,0,9,10,11,12};
        internal readonly record struct Joint(V Position,Q Rotation)
        {
            internal static Joint Blend(Joint a,Joint b,float weight)=>
                new(V.Lerp(a.Position,b.Position,weight),Q.Slerp(a.Rotation,b.Rotation,weight));
        }
        internal readonly Joint[] Keys;
        readonly int frames;
        internal ClipCycle(int count){frames=count; Keys=new Joint[count*Bones.Length];}
        internal Joint Read(int bone,float phase)
        {
            float frame=phase*frames;
            int i=(int)frame;
            return Joint.Blend(Keys[(i%frames)*Bones.Length+bone],Keys[((i+1)%frames)*Bones.Length+bone],frame-i);
        }
    }

    // Background analysis has no Unity calls. Store the clip and its time for each
    // frozen sample so a seek, pause or change of camera cannot restart a stride.
    internal sealed class MotionIndex
    {
        internal readonly int LocalActor;
        internal int Samples { get; private set; }
        internal int Actors { get; private set; }
        internal int Applied { get; private set; }
        internal ClipCycle[] Clips;
        internal MotionIndex(int localActor) => LocalActor=localActor;

        readonly record struct Sample(float Time,V Root,Q Facing,bool Crouch,bool Sprint);
        internal readonly record struct Step(float Time,float Phase,float Weight,int Clip,int Previous,float Mix);
        sealed class Track
        {
            public int Model;
            public float Span,Left,Right,LKnee,RKnee;
            public readonly List<Sample> Run=new();
            public readonly List<Step> Steps=new();
        }
        readonly Dictionary<int,Track> tracks=new();
        const int MaxSteps=2500000;
        static V Vec(Vector3 v)=>new(v.x,v.y,v.z);
        static Vector3 Point(V v)=>new Vector3{x=v.X,y=v.Y,z=v.Z};
        static Q Rot(Quaternion q)=>new(q.x,q.y,q.z,q.w);
        static Quaternion Rotation(Q q)=>new Quaternion{x=q.X,y=q.Y,z=q.Z,w=q.W};
        const float BlendTime=.14f;
        static float Smooth(float x)
        {
            x=Math.Clamp(x,0,1);
            return x*x*(3-2*x);
        }

        internal void Add(int actor,int model,float time,Vector3 position,Quaternion facing,float stance,int flags,
            Vector3 hip,Vector3 head,Vector3 lk,Vector3 lf,Vector3 rk,Vector3 rf)
        {
            if(actor==LocalActor || Samples>=MaxSteps)return;
            if(!tracks.TryGetValue(actor,out var tr))tracks.Add(actor,tr=new Track());
            var run=tr.Run;
            V root=Vec(position);
            float span=V.Distance(Vec(lf),Vec(rf));
            if((flags&1)!=0 || hip.y is <.43f or >1.25f || head.y<.85f || span is <.06f or >1.35f ||
                MathF.Min(lf.y,rf.y) is < -.18f or >.22f || lk.y<.08f || rk.y<.08f)
            {
                Flush(tr);
                return;
            }
            if(run.Count>0)
            {
                var prev=run[^1];
                float dt=time-prev.Time;
                if(dt<=0 || dt>.2f || model!=tr.Model || V.Distance(root,prev.Root)>dt*12+.12f ||
                    MathF.Abs(root.Y-prev.Root.Y)>dt*4+.08f || MathF.Abs(span-tr.Span)>.009f ||
                    MathF.Abs(lf.y-tr.Left)>.007f || MathF.Abs(rf.y-tr.Right)>.007f ||
                    MathF.Abs(lk.y-tr.LKnee)>.012f || MathF.Abs(rk.y-tr.RKnee)>.012f)
                    Flush(tr);
            }
            if(run.Count==0)
            {
                tr.Model=model; tr.Span=span;
                tr.Left=lf.y; tr.Right=rf.y; tr.LKnee=lk.y; tr.RKnee=rk.y;
            }
            run.Add(new Sample(time,root,Rot(facing),stance>=0 ? stance<.52f : hip.y<.74f,(flags&2)!=0));
        }

        void Flush(Track tr)
        {
            var run=tr.Run;
            if(run.Count>=4 && run[^1].Time-run[0].Time>=.17f)
            {
                float phase=0,change=-1;
                int left=0,right=0,clip=-1,previous=-1;
                for(int i=0;i<run.Count && Samples<MaxSteps;i++)
                {
                    float t=run[i].Time;
                    while(left<i && run[left+1].Time<t-.085f)left++;
                    while(right+1<run.Count && run[right].Time<t+.085f)right++;
                    V velocity=(run[right].Root-run[left].Root)/(run[right].Time-run[left].Time);
                    velocity.Y=0;
                    float speed=velocity.Length();
                    if(speed<.22f || speed>10)continue;
                    V local=V.Transform(velocity,Q.Conjugate(run[i].Facing));
                    int wanted=Locomotion.Select(MathF.Atan2(local.X,local.Z)*(180/MathF.PI),speed,run[i].Crouch,run[i].Sprint);
                    if(clip<0)clip=previous=wanted;
                    if(wanted!=clip && t-change>=BlendTime)
                    {
                        change=t;
                        previous=clip;
                        clip=wanted;
                    }
                    if(i>0)phase=(phase+speed*(t-run[i-1].Time)/Locomotion.Travel(clip))%1f;
                    float fade=Smooth(MathF.Min(t-run[0].Time,run[^1].Time-t)/BlendTime);
                    float weight=fade*Smooth((speed-.22f)/.48f);
                    if(weight<=0)continue;
                    if(tr.Steps.Count==0)Actors++;
                    tr.Steps.Add(new Step(t,phase,weight,clip,previous,Smooth((t-change)/BlendTime)));
                    Samples++;
                }
            }
            run.Clear();
        }
        internal void Finish()
        {
            foreach(var tr in tracks.Values)
            {
                Flush(tr);
                tr.Run.TrimExcess();
            }
        }

        internal bool Find(float time,Pose pose,out Step step)
        {
            step=default;
            if(!pose.Alive || pose.Prone || pose.Actor==LocalActor || pose.BonePositions?.Length is not >=29 ||
                !tracks.TryGetValue(pose.Actor,out var tr))return false;
            var steps=tr.Steps;
            int lo=0,hi=steps.Count;
            while(lo<hi)
            {
                int mid=(lo+hi)/2;
                if(steps[mid].Time<time)lo=mid+1; else hi=mid;
            }
            if(lo==steps.Count || steps[lo].Time!=time)return false;
            step=steps[lo];
            return true;
        }

        // Applied once per decoded pose, never to the source recording. Blend in
        // parent space so the bones keep their lengths through clip transitions.
        internal bool Apply(float time,Pose pose)
        {
            if(Clips==null || !Find(time,pose,out var step) || Clips[step.Clip] is not { } cycle)return false;
            var previous=step.Mix<1 ? Clips[step.Previous] : null;
            var bones=pose.BonePositions;
            var rotations=pose.BoneRotations;
            V root=Vec(pose.Position);
            var ids=ClipCycle.Bones;
            Span<ClipCycle.Joint> source=stackalloc ClipCycle.Joint[ids.Length];
            for(int i=0;i<ids.Length;i++)
            {
                int id=ids[i];
                V position=Vec(bones[id]);
                if(V.DistanceSquared(position,root) is <=.000001f or >=16f)return false;
                source[i]=new(position,Rot(rotations[id]));
            }
            var origin=new ClipCycle.Joint(root,Rot(pose.Rotation));
            for(int i=0;i<ids.Length;i++)
            {
                int id=ids[i],parent=ClipCycle.Parent[i];
                var before=parent<0 ? origin : source[parent];
                Q inverse=Q.Conjugate(before.Rotation);
                var recorded=new ClipCycle.Joint(V.Transform(source[i].Position-before.Position,inverse),
                    inverse*source[i].Rotation);
                var sample=cycle.Read(i,step.Phase);
                if(previous!=null)sample=ClipCycle.Joint.Blend(previous.Read(i,step.Phase),sample,step.Mix);
                var local=ClipCycle.Joint.Blend(recorded,sample,step.Weight);
                var after=parent<0 ? origin : new ClipCycle.Joint(Vec(bones[ids[parent]]),Rot(rotations[ids[parent]]));
                bones[id]=Point(after.Position+V.Transform(local.Position,after.Rotation));
                rotations[id]=Rotation(Q.Normalize(after.Rotation*local.Rotation));
            }
            // Keep the recorded view, arm actions, weapon and grip targets together
            // above Spine3. Indices 30..59 are local finger rotations with markers.
            V offset=Vec(bones[3])-source[3].Position;
            for(int i=4;i<bones.Length;i++)
            {
                if(i is >=13 and <=17 or >=24 and <=28 or >=30 and <60)continue;
                V point=Vec(bones[i]);
                if(V.DistanceSquared(point,root) is >.000001f and <16f)bones[i]=Point(point+offset);
            }
            pose.Eye=Point(Vec(pose.Eye)+offset);
            Applied++;
            return true;
        }
    }
}


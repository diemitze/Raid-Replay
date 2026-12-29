using System;
using System.IO;
using System.Threading;
using UnityEngine;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static float Distance(Vector3 a,Vector3 b)
        {
            float x=a.x-b.x,y=a.y-b.y,z=a.z-b.z;
            return MathF.Sqrt(x*x+y*y+z*z);
        }

        static bool VerifyMotion(MotionIndex motion,float time,Pose pose,int local)
        {
            var b=pose.BonePositions;
            if(b.Length<29)return false;
            float lt=Distance(b[13],b[15]),ls=Distance(b[15],b[16]);
            float rt=Distance(b[24],b[26]),rs=Distance(b[26],b[27]);
            if(!motion.Apply(time,pose))return false;
            Check(pose.Actor!=local && pose.Alive && !pose.Prone,"Protected pose changed");
            Check(Math.Abs(lt-Distance(b[13],b[15]))<.0005 && Math.Abs(ls-Distance(b[15],b[16]))<.0005 &&
                  Math.Abs(rt-Distance(b[24],b[26]))<.0005 && Math.Abs(rs-Distance(b[26],b[27]))<.0005,
                  "Leg length changed");
            for(int i=13;i<=28;i++)
            {
                if(i==18)i=24;
                var q=pose.BoneRotations[i];
                Check(Math.Abs(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w-1)<.001,"Invalid rotation");
            }
            return true;
        }

        // Two test keys exercise local rotation interpolation, without loading Unity.
        static ClipCycle[] TestClips()
        {
            var cycle=new ClipCycle(2);
            for(int i=0;i<2;i++)
            {
                int k=i*ClipCycle.Bones.Length;
                void Key(int index,float x,float y,float z,float tilt=0)=>
                    cycle.Keys[k+index]=new(new V(x,y,z),Q.CreateFromAxisAngle(V.UnitX,tilt));
                Key(0,0,.89f,0);Key(1,0,.05f,0);Key(2,0,.16f,0);Key(3,0,.18f,0);
                for(int s=0;s<2;s++)
                {
                    int j=4+5*s;
                    Key(j,s==0?-.1f:.1f,0,0);
                    Key(j+1,0,-.2f,.04f);
                    Key(j+2,0,-.21f,.04f,i==s ? 1f : 0);
                    Key(j+3,0,-.415f,-.08f);
                    Key(j+4,0,-.04f,.14f);
                }
            }
            var result=new ClipCycle[Locomotion.Count];
            Array.Fill(result,cycle);
            return result;
        }

        static void MotionChecks(string root)
        {
            var names=new System.Collections.Generic.HashSet<string>();
            for(int i=0;i<Locomotion.Count;i++)Check(names.Add(Locomotion.Name(i)),"Duplicate clip");
            string Select(float angle,float speed,bool crouch=false,bool sprint=false)=>
                Locomotion.Name(Locomotion.Select(angle,speed,crouch,sprint));
            Check(Select(-45,2.4f)=="walk_aim_320" && Select(45,2.4f)=="walk_aim_40" &&
                Select(90,3.2f)=="run_aim_90" && Select(180,1)=="walk_aim_slow_180" &&
                Select(-20,6)=="sprint_340" && Select(0,4,true)=="crouch_run_aim_0" &&
                Select(0,3.4f,false,true)=="sprint_slow_0","EFT clip direction and gait");
            foreach(int hz in new[]{20,30,60})
            {
                string dir=Path.Combine(root,"motion"+hz);
                using(var writer=new TapeWriter(dir))
                {
                    for(int i=0;i<3*hz;i++)
                    {
                        float t=(float)i/hz;
                        var frame=new Frame{Time=t};
                        for(int actor=0;actor<=9;actor++)
                        {
                            float z=actor==3 ? 0 : t*2;
                            if(actor==6 && t>=1)z+=50;
                            Vector3 At(float x,float y,float dz=0)=>Point(x,y,z+dz);
                            var pose=new Pose{Actor=actor,ModelId=actor,Alive=actor!=4,Position=At(0,0),
                                Rotation=new Quaternion{w=1},Look=new Quaternion{w=1},Eye=At(0,1.7f),
                                Joints=new Vector3[18],BonePositions=new Vector3[71],BoneRotations=new Quaternion[71],
                                Stance=actor>=5 ? .375f : -1,Prone=actor==5,Sprint=actor==7,Imitation=actor==8,HandsBusy=actor==7};
                            var b=pose.BonePositions;
                            Array.Fill(b,pose.Position);
                            Array.Fill(pose.BoneRotations,new Quaternion{w=1});
                            pose.Joints[3]=b[0]=At(0,.89f);
                            b[1]=At(0,.94f);b[2]=At(0,1.10f);b[3]=At(0,1.28f);
                            b[6]=At(0,1.56f);
                            b[12]=At(-.1f,1.3f,.21f);
                            b[60]=At(0,1.36f,.3f);
                            b[30]=At(0,1);
                            for(int s=0;s<2;s++)
                            {
                                int j=13+s*11;
                                float x=s==0 ? -.1f : .1f;
                                b[j]=At(x,.89f); b[j+1]=At(x,.69f,.04f);
                                b[j+2]=At(x,.48f,.08f);
                                float y=.065f;
                                if((actor==2 || t>2.65f) && s==0)y+=.13f*(.5f+.5f*MathF.Sin(10*t));
                                b[j+3]=At(x,y);
                                b[j+4]=At(x,y-.04f,.14f);
                            }
                            if(actor==9)b[15]=pose.Position;
                            frame.Poses.Add(pose);
                        }
                        Check(writer.Add(frame),"Motion fixture");
                    }
                }
                var motion=new MotionIndex(0);
                var deaths=TapeReader.ReadDeaths(dir,CancellationToken.None,motion);
                Check(deaths.Bodies.Count==1 && deaths.Bodies.ContainsKey(4),"Death index with motion metadata");
                using var raw=new TapeReader(dir);
                using var replay=new TapeReader(dir){Motion=motion};
                raw.Seek(1,out var untouched,out _,out _);
                var test=untouched.Poses[1];
                Check(motion.Find(1,test,out var chosen) && !motion.Apply(1,test),"Missing clips should leave tape alone");
                Check(Locomotion.Name(chosen.Clip)=="walk_aim_0" && Math.Abs(chosen.Phase-.5f)<.01f,"Phase from recorded travel");
                Check(motion.Find(1,untouched.Poses[8],out var low) && Locomotion.Name(low.Clip)=="crouch_aim_0","Recorded stance");
                motion.Clips=TestClips();
                int left=0,right=0;
                for(int i=0;i<3*hz;i++)
                {
                    float t=(float)i/hz;
                    raw.Seek(t,out var a,out _,out _);
                    replay.Seek(t,out var b,out _,out _);
                    foreach(var p in a.Poses)
                    {
                        var changed=b.Poses[p.Actor];
                        if(p.Actor>=5)Check(Math.Abs(p.Stance-.375f)<.001 && p.Joints.Length==18 &&
                            p.Prone==(p.Actor==5) && p.Sprint==(p.Actor==7) && p.Imitation==(p.Actor==8),"Movement state");
                        if(p.Actor is 0 or 2 or 3 or 4 or 5 or 9 || t>2.7f || (p.Actor==6 && i==hz))
                            for(int j=0;j<p.BonePositions.Length;j++)Check(Distance(p.BonePositions[j],changed.BonePositions[j])==0,"Unwanted repair "+p.Actor+" at "+t);
                        if(p.Actor==1 && t>.2f && t<2.4f)
                        {
                            if(changed.BonePositions[16].y>.12f)left++;
                            if(changed.BonePositions[27].y>.12f)right++;
                            Check(VerifyMotion(motion,t,p,0),"Gap inside walk");
                            Position(p.BonePositions[16],changed.BonePositions[16]);
                        }
                        if(p.Actor==7)
                        {
                            Check(changed.HandsBusy && Distance(p.BonePositions[30],changed.BonePositions[30])==0,"Finger or action changed");
                            Check(Math.Abs(Distance(p.BonePositions[12],p.BonePositions[60])-Distance(changed.BonePositions[12],changed.BonePositions[60]))<.0001,"Lost grip");
                        }
                    }
                }
                Check(left>hz/4 && right>hz/4,"Missing alternating steps");
                replay.Seek(1.05f,out var first,out _,out _);
                replay.Seek(0,out _,out _,out _);
                replay.Seek(1.05f,out var again,out _,out _);
                Check(Distance(first.Poses[1].BonePositions[16],again.Poses[1].BonePositions[16])==0,"Seek phase");
            }
            Console.WriteLine("PASS • EFT clip selection, missing clips, test keys, live legs, idle, prone, death, teleport, hands, seek, 20/30/60 Hz");
        }
    }
}

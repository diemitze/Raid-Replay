using System;
using System.Numerics;
using U=UnityEngine;

namespace RaidReplay
{
    internal static class FilmRigChecks
    {
        static void Check(bool success,string detail)
        {
            if(!success)throw new Exception("FilmMaker • "+detail);
        }
        public static void Run()
        {
            static Pose PoseAt(float x,float roll)
            {
                var p=new Pose{
                    Position=new U.Vector3{x=x},Eye=new U.Vector3{x=x,y=1.6f},
                    Rotation=new U.Quaternion{w=1},Look=new U.Quaternion{w=1},
                    Joints=new U.Vector3[18],BonePositions=new U.Vector3[61],BoneRotations=new U.Quaternion[61]};
                p.Joints[16]=p.BonePositions[60]=new U.Vector3{x=x,y=1.5f};
                p.Joints[17]=new U.Vector3{x=x,y=1.5f,z=.62f};
                p.BoneRotations[60]=new U.Quaternion{z=MathF.Sin(roll/2),w=MathF.Cos(roll/2)};
                return p;
            }
            var a=PoseAt(10,.2f);
            var b=PoseAt(20,.2f+MathF.PI/2);
            var offset=FilmRig.Calibrate(a,a,0);
            Check(FilmRig.Resolve(FilmMount.Weapon,a,b,1,offset,out var origin,out var rotation) &&
                origin==new Vector3(20,1.5f,0) && Vector3.Distance(Vector3.Transform(Vector3.UnitX,rotation),Vector3.UnitY)<.00001f,
                "Rigid weapon camera did not inherit roll");
            a.BonePositions=b.BonePositions=null;
            Check(FilmRig.Resolve(FilmMount.Weapon,a,b,.6f,default,out origin,out rotation) &&
                Math.Abs(origin.X-16)<.0001f && rotation==Quaternion.Identity,"Old joint-only weapon mount");
            Check(FilmRig.Resolve(FilmMount.Eyes,a,b,.5f,default,out var eye,out _) && eye==new Vector3(15,1.6f,0),"POV");
            Check(FilmRig.Resolve(FilmMount.Body,a,b,.5f,default,out var body,out _) &&
                Math.Abs(body.Y-1.6f*.76f)<.001f,"Body height");
            a.Joints=null;
            Check(!FilmRig.Resolve(FilmMount.Weapon,a,b,.5f,default,out _,out _) &&
                !FilmRig.Resolve(FilmMount.Body,null,null,0,default,out _,out _),"Missing mounts");
            Console.WriteLine("PASS • FilmMaker body, POV, weapon roll, legacy joints and missing actors");
        }

        public static void Verify(TapeReader reader,RaidInfo info)
        {
            if(info.Duration<.1f)return;
            int samples=0,weapon=0,mesh=0;
            var film=new FilmProject{In=0,Out=Math.Min(info.Duration,5),Speed=1};
            foreach(int fps in new[]{24,30,60})
            {
                film.Fps=fps;
                for(int i=0;i<film.TotalFrames;i++)
                {
                    float t=film.FrameTime(i);
                    reader.Seek(t,out var f,out var g,out float blend);
                    var a=f.Poses.Find(p=>p.Actor==info.LocalActor);
                    if(a==null)continue;
                    var b=g.Poses.Find(p=>p.Actor==a.Actor)??a;
                    var rotation=FilmRig.Calibrate(a,b,blend);
                    foreach(FilmMount mode in Enum.GetValues<FilmMount>())
                    {
                        if(!FilmRig.Resolve(mode,a,b,blend,rotation,out var pivot,out var rot))
                        {
                            Check(mode==FilmMount.Weapon,"lost actor unexpectedly");
                            continue;
                        }
                        Check(float.IsFinite(pivot.Length()) && Math.Abs(rot.Length()-1)<.001f,"Non-finite camera");
                        if(mode==FilmMount.Weapon)
                        {
                            weapon++;
                            if(rotation!=default)mesh++;
                        }
                    }
                    samples++;
                }
            }
            Console.WriteLine($"PASS • FilmMaker on tape, 24/30/60 fps, samples={samples}, weapon={weapon}, full rig={mesh}");
        }
    }
}

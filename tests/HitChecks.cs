using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static bool VisiblePair(HitFraming.View view,Pose victim,Pose other,Vector3? impact,float w,float h)
        {
            double yaw=view.Yaw*Math.PI/180, pitch=view.Pitch*Math.PI/180;
            double focal=h/(2*Math.Tan(view.Fov*Math.PI/360));
            var origin=HitFraming.Center(victim);
            float dx=origin.x-view.Eye.X, dy=origin.y-view.Eye.Y, dz=origin.z-view.Eye.Z;
            float fog=HitFog.Between(victim.Position,other?.Position).At(MathF.Sqrt(dx*dx+dy*dy+dz*dz)).start;
            bool Inside(Vector3 p)
            {
                double x=p.x-view.Eye.X, y=p.y-view.Eye.Y, z=p.z-view.Eye.Z;
                double a=x*Math.Sin(yaw)+z*Math.Cos(yaw);
                double depth=a*Math.Cos(pitch)-y*Math.Sin(pitch);
                double u=w/2+focal*(x*Math.Cos(yaw)-z*Math.Sin(yaw))/depth;
                double v=h/2-focal*(a*Math.Sin(pitch)+y*Math.Cos(pitch))/depth;
                return depth>HitCells.NearClip && depth<fog && u>HitFraming.Left(w)+48 &&
                    u<w-HitFraming.Right(w)-42 && v>96 && v<h-80;
            }
            if (impact.HasValue && !Inside(impact.Value)) return false;
            foreach (var actor in new[]{victim,other})
            {
                if (actor==null) continue;
                foreach (var p in actor.BonePositions.Take(29))
                {
                    float x=p.x-actor.Position.x,y=p.y-actor.Position.y,z=p.z-actor.Position.z;
                    if (x*x+y*y+z*z is > .000001f and < 16 && !Inside(p)) return false;
                }
            }
            return true;
        }

        static void FramingChecks()
        {
            static Pose Body(float x,float y,float z) => new Pose {
                Position=Point(x,y,z), BonePositions=new[] { Point(x,y+.8f,z), Point(x,y+.05f,z),
                    Point(x+.28f,y+1.4f,z+.3f), Point(x-.28f,y+1.2f,z-.15f),
                    Point(x,y+1.35f,z),Point(x,y+1.45f,z),Point(x,y+1.75f,z) }
            };
            var victim=Body(0,0,0);
            var hit=Point(.08f,1.15f,-.2f);
            var nearby=Body(1.5f,0,0);
            foreach (var (w,h) in new[]{ (1800,984), (1566,844), (1800,1350), (2250,970) })
            foreach (var shooter in new[]{ nearby, Body(.4f,0,.7f), Body(-1,-4.36f,-9),
                Body(5,9,13), Body(120,12,-50), Body(0,8,0), Body(0,0,0), null })
            {
                var view=HitFraming.Choose(victim,shooter,hit,30,0,w,h,null);
                Check(view.Distance is >=1.35f and <=8 && VisiblePair(view,victim,shooter,hit,w,h),
                    $"Hit camera missed actor at {w}x{h} with X={shooter?.Position.x} Y={shooter?.Position.y}");
                Check(view.Pair==(shooter!=null && (shooter.Position.y!=0 || shooter.Position.x!=0)),
                    "Unusable or missing shooter must use the single view");
            }
            var empty=HitFraming.Choose(victim,nearby,hit,30,0,1800,984,null);
            float wallZ=Math.Sign(empty.Eye.Z);
            var wall=new List<HitFraming.Box>{ new HitFraming.Box(Point(-5,-1,wallZ-.1f),Point(5,4,wallZ+.1f)) };
            var clear=HitFraming.Choose(victim,nearby,hit,30,0,1800,984,wall);
            Check(clear.Eye.Z*wallZ<0 && clear.Pair && VisiblePair(clear,victim,nearby,hit,1800,984),
                "Camera should change sides when the impact is blocked");
            var stairs=Body(-1,-4.36f,-5.3f);
            var cabin=new List<HitFraming.Box>{ new HitFraming.Box(Point(-2.5f,-.05f,.55f),Point(5,2.75f,3.4f)) };
            var elevated=HitFraming.Choose(victim,stairs,hit,0,0,1800,984,cabin);
            Check(elevated.Pair && elevated.Pitch>55 && VisiblePair(elevated,victim,stairs,hit,1800,984),
                "Camera should look over cover on stairs");
            // The broad bounds of a combined room contain the subject AND the
            // lens. A wall inside those bounds must still receive a precise ray.
            var room=new HitFraming.Box(Point(-9,-1,-9),Point(9,8,9));
            var start=new System.Numerics.Vector3(0,1,0);
            var inverse=HitFraming.Inverse(empty.Eye-start);
            Check(room.Intersects(start,inverse) && !room.Blocks(start,inverse),
                "A ray inside a combined room bypassed the surface test");
            var opposite=HitFraming.Choose(victim,nearby,hit,30,0,1800,984,
                new List<HitFraming.Box>{room},(p,eye)=>eye.Z*wallZ>.3f);
            Check(opposite.Eye.Z*wallZ<0 && opposite.Pair, "A wall was accepted inside a room mesh");
            var tight=HitFraming.Choose(victim,nearby,hit,30,0,1800,984,null,
                (p,eye)=>eye.X*eye.X+eye.Z*eye.Z>2.25f*2.25f || eye.Y<.1f || eye.Y>2.1f);
            Check(tight.Fov>42 && tight.Pair && VisiblePair(tight,victim,nearby,hit,1800,984),
                "A shorter wide view should keep the pair in a small room");
            var recess=HitFraming.Choose(victim,null,hit,30,0,1800,984,null,
                (p,eye)=>eye.X*eye.X+eye.Z*eye.Z>.7f*.7f || eye.Y<0 || eye.Y>1.8f);
            Check(recess.Distance<1.35f && recess.Eye.X*recess.Eye.X+recess.Eye.Z*recess.Eye.Z<=.7f*.7f,
                "Close-up must stay on the victim's side of the wall");
            Console.WriteLine("PASS • hit camera, near and distant pairs, vertical shots, panels, obstruction and fallback");
        }

        static void FikaChecks(string root)
        {
            Check(HitTape.Accept(false,false,true,false) && HitTape.Accept(false,false,false,true),
                "Local damage and ordinary outgoing hits must still use EFT");
            Check(!HitTape.Accept(true,true,true,true) && !HitTape.Accept(true,true,false,false)
                && !HitTape.Accept(true,false,false,true), "Fika accepted self, third party or non-observed hit");
            var tape = new HitTape(0);
            var pose = Generate(60,30,2).Poses[1];
            var point = Point(1,2,3);
            int n = 0;
            foreach (int part in new[]{0,5,5,6,2,2,5})
            {
                foreach (bool fika in new[]{false,true})
                {
                    if (!HitTape.Accept(fika,true,false,true)) continue;
                    Check(tape.Append(new HitRecord { Time=++n, Victim=1, Part=part, Kind=HitKind.Strike,
                        Point=point, Pose=pose }, fika), "Fika append failed");
                }
            }
            tape.ConfirmFikaKill(1,5,point);
            Check(tape.FikaCount==7 && tape.Events.Count==7 && tape.Incoming==0,
                "Missing or duplicated observed hits");
            for (int i=0;i<2;i++)
                tape.Append(new HitRecord { Time=8, Victim=1, Part=1, Point=point }, true);
            tape.ConfirmFikaKill(1,1,Point(1,2,4));
            var dir = Directory.CreateDirectory(Path.Combine(root,"fika")).FullName;
            tape.Save(dir);
            var raid = new RaidInfo { LocalActor=0, Actors={new Actor(),new Actor()} };
            var read = HitTape.Load(dir,raid);
            Check(read.Events.Count==9 && read.Events.All(h=>h.ShooterActor==0 && h.Victim==1 && h.Loss==null)
                && read.Events.Count(h=>h.Lethal)==1 && read.Events[6].Lethal
                && read.Events.Take(7).All(h=>h.Kind==HitKind.Strike && h.Pose?.Actor==1),
                "Fika hit pose, shooter, confirmed death, unknown HP or simultaneous pellets");
            Console.WriteLine("PASS • Fika: 7 melee hits, separate pellets, confirmed death and no duplicate EFT events");
        }

        static void ZoomChecks()
        {
            float At100ms(int fps)
            {
                var z = new HitZoom();
                z.Scroll(-3,3);
                Check(z.Scale==1,"Wheel jumped immediately");
                for(int i=0;i<fps/10;i++) z.Advance(1f/fps);
                return z.Scale;
            }
            float partial = At100ms(60);
            Check(partial>1 && partial<MathF.Exp(.285f) && Math.Abs(At100ms(30)-At100ms(120))<.00001f,
                "Inconsistent zoom speed");
            var zoom = new HitZoom();
            zoom.Scroll(-3,3);
            zoom.Scroll(-3,3);
            for(int i=0;i<60;i++) zoom.Advance(1f/60);
            Check(!zoom.Advance(.02f) && Math.Abs(zoom.Scale-MathF.Exp(.57f))<.00001f,"Lost wheel input");
            zoom.Scroll(100,4);
            zoom.Advance(.016f);
            float previous=zoom.Scale;
            zoom.Scroll(-100,4);
            zoom.Advance(.016f);
            Check(zoom.Scale>previous,"Zoom direction change");
            for(int i=0;i<60;i++) zoom.Advance(1f/60);
            Check(Math.Abs(zoom.Scale-5)<.00001f,"Maximum zoom");
            zoom.Scroll(100,4);
            for(int i=0;i<60;i++) zoom.Advance(1f/60);
            Check(zoom.Scale==.5f,"Zoom beyond far stop");
            zoom.Scroll(-3,4);
            zoom.Advance(.016f);
            zoom.Reset();
            Check(zoom.Scale==1 && !zoom.Advance(.016f),"Zoom carried into next hit");
            Console.WriteLine("PASS • smooth hit zoom at 30/60/120 fps, reversal, limits, rest and reset");
        }

        static void HitChecks(string root)
        {
            ZoomChecks();
            FikaChecks(root);
            FramingChecks();
            var factory = Point(39, 0, 30);
            var unknown = HitFog.Between(factory,null);
            Check(unknown.At(3)==(4f,17f) && unknown.Range==28, "Missing shooter changed fallback fog");
            Check(HitCells.Near(528, factory,unknown.Range) && !HitCells.Near(531, factory,unknown.Range) &&
                !HitCells.Near(528, Point(900,0,900),unknown.Range),
                "Factory scene selection");
            var close = HitFog.Between(factory,Point(40,0,30));
            var high = HitFog.Between(factory,Point(42,4,30));
            var distant = HitFog.Between(factory,Point(139,0,30));
            Check(close.At(.45f)==(4f,17f) && close.At(3)==(6f,19f) && high.At(3)==(10f,23f),
                "Fog must use the distance in 3D and leave space around the characters");
            Check(distant.At(3)==(105f,118f) && distant.At(8)==(110f,123f) &&
                distant.Range>distant.At(8).end+1 && HitCells.Near(531,factory,distant.Range) &&
                !HitCells.Near(531,factory,close.Range), "Switching hit range must update the scene selection");
            Check(HitFog.Between(factory,Point(float.NaN,0,30)).At(4)==unknown.At(4), "Invalid fog distance");
            foreach (float d in new[] { .1f, 3f, 9.9f, 28f, 50f, 225f, 800f })
            foreach (float zoom in new[] { .45f, 3f, HitFog.MaxZoomDistance })
            {
                var fog=HitFog.Between(Point(0,0,0),Point(0,0,d));
                var (start,end)=fog.At(zoom);
                Check(start>=d+zoom+2 && Math.Abs(end-start-13)<.001f && end+1<fog.Range,
                    "Participants or trajectory clipped by fog");
            }
            var lib = new Library(Path.Combine(root,"hit-checks"), Console.WriteLine);
            var info = new RaidInfo {
                Duration = 10, LocalActor = 1, Actors = { new Actor(), new Actor() },
                Kills = { new Kill { Time = 5, BodyPart = "Голова", Ammo = "Test" } },
                Shots = { new Shot { Actor = 1, Time = 4, Points = new[] { Point(1,2,3), Point(4,5,6) } } }
            };
            var dir = lib.Folder(info);
            Directory.CreateDirectory(dir);
            Library.Commit(dir,info);
            string metadata = Path.Combine(dir,"raid.json");
            var before = File.ReadAllText(metadata);
            var legacy = lib.All().Single();
            Check(!before.Contains("\"Hits\"") && legacy.Hits == null && HitTape.Load(dir, legacy) == null &&
                lib.Shots(legacy).Count == 1 && legacy.Kills.Count == 1 &&
                Directory.GetFiles(dir).Length == 2 && before == File.ReadAllText(metadata), "Legacy raid was modified");

            var tape = new HitTape(1);
            var source = Generate(60,30,2);
            var shot = new HitRecord {
                Time = 2, Victim = 0, Shooter = "Игрок", Part = 3, Pose = source.Poses[0],
                Point = Point(1.25f,2,3), Direction = Point(0,0,-1),
                AmmoId = "template", Ammo = "Патрон", BaseDamage = 30, Penetration = 12
            };
            shot.Measure(new float[] { 10, 20, 10, 2, 15, 17, 18 }, new float[] { 9, 17.5f, 10, 0, 15, 16, 19 });
            Check(shot.Total == 6.5f && shot.Loss[3] == 2 && shot.Loss[6] == 0, "Damage was not measured per part");
            tape.Events.Add(shot);
            var incoming = new HitRecord { Time = 2, Victim = 1, Part = 1, Pose = source.Poses[1], ShooterActor = 0,
                ShooterPose = source.Poses[0] };
            incoming.Measure(new float[] { 5, 0, 0, 0, 0, 0, 0 }, new float[] { -30, 0, 0, 0, 0, 0, 0 });
            Check(incoming.Total == 5, "Lethal hit counted excess damage as lost HP");
            incoming.Measure(new float[7], new float[] { float.NaN, 0, 0, 0, 0, 0, 0 });
            Check(incoming.Loss == null, "Invalid HP read shown as zero damage");
            incoming.Measure(new float[7], new float[7]);
            tape.Events.Add(incoming);
            var missing = new HitRecord { Time = 3, Victim = 1, Part = 0, Kind = HitKind.Fragment, Lethal = true };
            missing.Measure(null, new float[7]);
            tape.Events.Add(missing);

            var raid = new RaidInfo { Duration = 10, LocalActor = 1, Actors = info.Actors, Hits = tape };
            var next = lib.Folder(raid);
            Directory.CreateDirectory(next);
            tape.Save(next);
            Library.Commit(next,raid);
            var copy = HitTape.Load(next, lib.All().Single(r => r.Id == raid.Id));
            Check(copy.Events.Count == 3 && copy.Incoming == 2 && !copy.IsIncoming(copy.Events[0]) &&
                copy.IsIncoming(copy.Events[1]) && copy.Events[1].Time == copy.Events[0].Time, "Hit direction or order");
            var first = copy.Events[0];
            Check(HitTape.ShooterIndex(raid,first)==1 && HitTape.ShooterIndex(raid,copy.Events[1])==0,
                "Recorded attacker index");
            var legacyHit = new HitRecord { Victim = 1, Shooter = "Example" };
            raid.Actors[0].Name = "Example";
            Check(HitTape.ShooterIndex(raid,legacyHit)==0,"Legacy attacker");
            raid.Actors[1].Name = "Example";
            Check(HitTape.ShooterIndex(raid,legacyHit)==-1,"Ambiguous legacy attacker");
            Check(first.BaseDamage == 30 && first.Penetration == 12 && first.Ammo == "Патрон" &&
                first.AmmoId == "template" && first.Shooter == "Игрок" && first.Part == 3 &&
                first.Loss.SequenceEqual(shot.Loss), "Round data or damage");
            Position(first.Point.Value,shot.Point.Value);
            Position(first.Direction.Value,shot.Direction.Value);
            Same(source,new Frame { Time = 2, Poses = { first.Pose, copy.Events[1].Pose } });
            Check(copy.Events[0].ShooterPose==null && copy.Events[1].ShooterPose?.Actor==0,"Exact attacker at hit time");
            Same(source,new Frame { Time = 2, Poses = { copy.Events[1].ShooterPose,copy.Events[1].Pose } });
            Check(copy.Events[1].Total == 0 && copy.Events[2].Total == -1 && copy.Events[2].Pose == null &&
                copy.Events[2].Kind == HitKind.Fragment && copy.Events[2].Lethal &&
                copy.Events[2].Point == null && copy.Events[2].Direction == null, "Zero loss vs. unavailable data");

            string file = Path.Combine(next,HitTape.FileName);
            var bytes = File.ReadAllBytes(file);
            Check(BitConverter.ToInt32(bytes,0)==0x33485252,"Two-pose hit format");
            var oldFormat=(byte[])bytes.Clone();
            BitConverter.GetBytes(0x32485252).CopyTo(oldFormat,0);
            File.WriteAllBytes(file,oldFormat);
            Invalid(()=>HitTape.Load(next,raid),"Legacy format accepted two poses");
            File.WriteAllBytes(file,bytes);
            using (var stream = File.OpenWrite(file)) stream.SetLength(bytes.Length-1);
            Invalid(() => HitTape.Load(next,raid), "Truncated hit tape");
            foreach (var (offset,value) in new[] { (0,0), (4,int.MaxValue), (8,BitConverter.SingleToInt32Bits(float.NaN)), (12,2), (16,2), (20,7) })
            {
                var bad = (byte[])bytes.Clone();
                BitConverter.GetBytes(value).CopyTo(bad,offset);
                File.WriteAllBytes(file,bad);
                Invalid(() => HitTape.Load(next,raid), "Invalid hit tape at " + offset);
            }
            Check(lib.All().Count == 2, "Broken hit data hid the recording");
            lib.Delete(raid);
            Check(!Directory.Exists(next) && !File.Exists(Path.Combine(dir,HitTape.FileName)) &&
                File.ReadAllText(metadata) == before, "Hit cleanup affected the wrong recording");
            var empty = new RaidInfo { Actors = { new Actor() } };
            string third = lib.Folder(empty);
            Directory.CreateDirectory(third);
            new HitTape(0).Save(third);
            Check(HitTape.Load(third,empty).Events.Count == 0, "New empty hit list");
            lib.Delete(empty);
            lib.Delete(info);
            Console.WriteLine("PASS • hit poses, simultaneous hits, HP, ammo, empty, legacy, malformed data and cleanup");
        }
    }
}

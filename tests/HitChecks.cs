using System;
using System.IO;
using System.Linq;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static void HitChecks(string root)
        {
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
            var incoming = new HitRecord { Time = 2, Victim = 1, Part = 1, Pose = source.Poses[1], ShooterActor = 0 };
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
            Check(copy.Events[1].Total == 0 && copy.Events[2].Total == -1 && copy.Events[2].Pose == null &&
                copy.Events[2].Kind == HitKind.Fragment && copy.Events[2].Lethal &&
                copy.Events[2].Point == null && copy.Events[2].Direction == null, "Zero loss vs. unavailable data");

            string file = Path.Combine(next,HitTape.FileName);
            var bytes = File.ReadAllBytes(file);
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

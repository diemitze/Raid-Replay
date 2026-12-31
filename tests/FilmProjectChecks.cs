using System;
using System.IO;
using System.Numerics;

namespace RaidReplay
{
    internal static class FilmProjectChecks
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new Exception("FilmMaker • " + message);
        }

        static void Invalid(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("FilmMaker • invalid project was accepted");
        }

        static bool Near(float a, float b) => MathF.Abs(a - b) < .0001f;
        static FilmKey Key(float time, float x) => new() { Time = time, Position = new Vector3(x, 0, 0) };

        public static void Run(string root)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "film")).FullName;
            string path = Path.Combine(dir, FilmProject.FileName);
            var project = FilmProject.Load(dir, "raid", 120, 2);
            foreach(bool orbit in new[]{true,false})
            {
                var move=project.Clone();
                Check(move.StartMove(7,1,orbit,k=>k) && move.Keys.Count==(orbit?7:2) && move.In==7 &&
                    move.Out==(orbit?12:10) && !move.StartMove(8,1,orbit,k=>k),"starter move and overwrite guard");
                foreach(var k in move.Keys)
                {
                    var view=Quaternion.CreateFromYawPitchRoll(k.Yaw*MathF.PI/180,k.Pitch*MathF.PI/180,0);
                    Check(Vector3.Dot(Vector3.Transform(Vector3.UnitZ,view),Vector3.Normalize(-k.Position))>.9999f,"camera faces actor");
                }
            }
            Check(project.Keys.Count == 0 && project.Sample(0, null) == null && project.Find(0) == -1 &&
                  project.In == 0 && project.Out == 120 && !File.Exists(path), "opening an unedited recording");
            Check(project.Put(Key(10, 10)) == 0 && project.Put(Key(0, 0)) == 0 &&
                  project.Put(Key(5, 4)) == 1 && project.Put(Key(5.0005f, 5)) == 1 &&
                  project.Keys.Count == 3 && project.Keys[1].Time == 5 && project.Find(5.002f) == -1 &&
                  project.Find(4.9995f) == 1, "key ordering and replacement");
            var copy = project.Clone();
            copy.Keys[1].Fov = 110;
            copy.Keys.RemoveAt(2);
            Check(project.Keys.Count == 3 && project.Keys[1].Fov == 62, "undo isolation");

            var start = project.Keys[0];
            var end = project.Keys[1];
            start.Curve = FilmCurve.Linear;
            start.Yaw = 350;
            end.Yaw = 10;
            start.Roll = -175;
            end.Roll = 175;
            start.Pitch = -10;
            end.Pitch = 60;
            start.Fov = 80;
            end.Fov = 40;
            var linear = project.Sample(2.5f, key => key);
            Check(Near(linear.Position.X, 2.5f) && Near(linear.Fov, 60) && Near(linear.Pitch, 25) &&
                  Near(linear.Yaw % 360, 0) && Near(Math.Abs(linear.Roll), 180), "linear lens and shortest angles");
            Check(start.Yaw == 350 && project.Sample(5, null).Yaw == 10 &&
                  project.Sample(-1, null).Position.X == 0 && project.Sample(12, null).Position.X == 10, "held endpoints");

            end.Actor = 1;
            end.Mount = FilmMount.Weapon;
            end.WeaponFrame = Quaternion.CreateFromYawPitchRoll(.55f,.1f,-.2f);
            end.FallbackPosition = new Vector3(3, 5, 11);
            end.FallbackRoll = -4;
            end.FallbackPitch = 13;
            end.FallbackYaw = 87;
            FilmKey Resolve(FilmKey key)
            {
                if (key.Mount == FilmMount.Free) return key;
                var world = key.Clone();
                world.Position += Vector3.UnitZ * 10;
                return world;
            }
            Check(project.Sample(2.5f, Resolve).Position == new Vector3(2.5f, 0, 5), "blend changing mounts in world space");
            end.Curve = FilmCurve.Cut;
            Check(project.Sample(9.9999f, Resolve).Position == new Vector3(5, 0, 10) &&
                  project.Sample(10, Resolve).Position == new Vector3(10, 0, 0), "cut holds a mounted pose until the next key");
            start.Curve = FilmCurve.Smooth;
            var eased = project.Sample(1.25f, Resolve);
            Check(Near(eased.Position.X, 5*.15625f) && Near(eased.Yaw, 350 + 20*.15625f), "ease isolated from the next shot");

            var arc = new FilmProject();
            arc.Put(Key(0, 0));
            arc.Put(Key(1, 1));
            arc.Put(new FilmKey { Time = 5, Position = new Vector3(1, 4, 0), Fov = 150 });
            arc.Put(new FilmKey { Time = 5.05f, Position = new Vector3(1, 44, 0), Fov = 151 });
            var p = arc.Sample(.999f, null).Position;
            var q = arc.Sample(1.001f, null).Position;
            var mid = arc.Keys[1].Position;
            Check(Vector3.Distance((mid-p)/.001f, (q-mid)/.001f) < .01f && q.Y > 0 && q.X > 1,
                  "continuous velocity through a turn with unequal durations");
            float previous = 0;
            for (int i = 0; i <= 505; ++i)
            {
                var f = arc.Sample(i / 100f, null);
                Check(f.Fov >= previous && f.Fov <= 151 && (i > 500 || f.Position.Y <= 4.001f),
                      "bounded tangents and monotone FOV");
                previous = f.Fov;
            }

            foreach (int fps in new[] { 24, 30, 60 })
            {
                project.Fps = fps;
                project.In = .2f;
                project.Out = 3.2f;
                project.Speed = .5f;
                Check(project.TotalFrames == fps*6 && project.FrameTime(0) == project.In &&
                      Near(project.FrameTime(fps), .7f) && project.FrameTime(project.TotalFrames-1) < project.Out,
                      "fixed clock " + fps);
            }
            project.In = 1;
            project.Out = 1.1f;
            project.Speed = 1;
            Check(project.TotalFrames == 6, "decimal endpoint is exclusive");
            project.Out = 1.101f;
            Check(project.TotalFrames == 7, "partial last frame");
            project.Out = 120;
            project.Width = 3840;
            project.Height = 2160;
            project.Png = true;
            project.Save(dir);
            project.Speed = .25f;
            project.Save(dir);
            var restored = FilmProject.Load(dir, "raid", 120, 2);
            var mount = restored.Keys[1];
            Check(restored.Speed == .25f && restored.TotalFrames == 119*60*4 && restored.Png &&
                  restored.Width == 3840 && restored.Height == 2160 && mount.Position == end.Position &&
                  mount.FallbackPosition == end.FallbackPosition && mount.FallbackYaw == 87 &&
                  mount.FallbackPitch == 13 && mount.FallbackRoll == -4 && mount.Curve == FilmCurve.Cut &&
                  mount.Actor == 1 && mount.Mount == FilmMount.Weapon && mount.WeaponFrame == end.WeaponFrame, "atomic project round trip");
            Invalid(() => FilmProject.Load(dir, "foreign", 120, 2));
            Invalid(() => FilmProject.Load(dir, "raid", 120, 1));
            Invalid(() => FilmProject.Load(dir, "raid", 30, 2));
            var original = File.ReadAllText(path);
            foreach (Action<FilmProject> breakProject in new Action<FilmProject>[] {
                x => x.Width = 721, x => x.Height = -1, x => x.Fps = 120, x => x.Speed = 0, x => x.In = x.Out,
                x => x.Keys.Reverse(), x => x.Keys[1].Time = float.NaN, x => x.Keys[1].Actor = -1,
                x => x.Keys[0].Actor = 0, x => x.Keys[1].Fov = 180, x => x.Keys[0].Roll = float.PositiveInfinity,
                x => x.Keys[0].Curve = (FilmCurve)99, x => x.Keys[1].FallbackPosition = new Vector3(float.NaN)
            })
            {
                var invalid = project.Clone();
                breakProject(invalid);
                Invalid(() => invalid.Save(dir));
            }
            Check(File.ReadAllText(path) == original && Directory.GetFiles(dir, "*.tmp").Length == 0, "failed save preserves last edit");
            File.WriteAllText(path, "{");
            Invalid(() => FilmProject.Load(dir, "raid", 120, 2));
            Check(File.ReadAllText(path) == "{", "corrupt file is untouched");
            string empty = Directory.CreateDirectory(Path.Combine(dir, "zero")).FullName;
            Check(FilmProject.Load(empty, "zero", 0, 1).TotalFrames == 0, "zero-length recording");
            Console.WriteLine("PASS • FilmMaker curves, mounts, cuts, frame clock and project storage");
        }
    }
}

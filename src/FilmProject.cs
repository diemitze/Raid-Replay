using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaidReplay
{
    internal enum FilmMount { Free, Body, Weapon, Eyes }
    internal enum FilmCurve { Smooth, Linear, Cut }

    internal sealed class FilmKey
    {
        [JsonRequired] public float Time, Fov = 62, Roll, Yaw, Pitch;
        [JsonRequired] public Vector3 Position;
        [JsonRequired] public int Actor = -1;
        [JsonRequired] public FilmMount Mount;
        public Quaternion WeaponFrame;
        [JsonRequired] public FilmCurve Curve;
        // A world-space backup keeps a shot usable if its subject is missing.
        [JsonRequired] public Vector3 FallbackPosition;
        [JsonRequired] public float FallbackYaw, FallbackPitch, FallbackRoll;

        public FilmKey Clone() => (FilmKey)MemberwiseClone();
    }

    internal sealed class FilmProject
    {
        public const string FileName = "film.json";
        const int MaxBytes = 16 * 1024 * 1024;
        const float Tolerance = .001f;
        static readonly JsonSerializerOptions Settings = new() { IncludeFields = true, MaxDepth = 8 };

        [JsonRequired] public int Version = 1;
        [JsonRequired] public string RaidId;
        [JsonRequired] public List<FilmKey> Keys = new();
        [JsonRequired] public float In, Out, Speed = 1;
        [JsonRequired] public int Fps = 30, Width = 1920, Height = 1080;
        [JsonRequired] public bool Png;
        float duration = 86400;
        int actorCount = 4096;

        public FilmProject Clone()
        {
            var copy = (FilmProject)MemberwiseClone();
            copy.Keys = Keys.ConvertAll(key => key.Clone());
            return copy;
        }

        // Use the frame index as the clock. Accumulating float deltas drifts in long raids.
        float At(int index) => (float)(In + (double)index * Speed / Fps);

        [JsonIgnore]
        public int TotalFrames
        {
            get
            {
                if (!(Out > In && Fps > 0 && Speed > 0)) return 0;
                int count = checked((int)Math.Ceiling(((double)Out - In) * Fps / Speed));
                // Decimal endpoints such as 0.1f may round up to one extra frame.
                while (count > 0 && At(count - 1) >= Out) --count;
                return count;
            }
        }

        public float FrameTime(int index) => index >= 0 && index < TotalFrames
            ? At(index) : throw new ArgumentOutOfRangeException(nameof(index));

        int LowerBound(float time)
        {
            int lo = 0, hi = Keys.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (Keys[mid].Time < time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        public int Find(float time)
        {
            int i = LowerBound(time);
            if (i > 0 && (i == Keys.Count || time - Keys[i-1].Time <= Keys[i].Time - time)) --i;
            return i < Keys.Count && Math.Abs(Keys[i].Time - time) <= Tolerance ? i : -1;
        }

        public int Put(FilmKey key)
        {
            if (!(key.Time >= 0 && key.Time <= duration)) throw new ArgumentOutOfRangeException(nameof(key));
            int index = Find(key.Time);
            var copy = key.Clone();
            if (index >= 0)
            {
                copy.Time = Keys[index].Time;
                Keys[index] = copy;
            }
            else
            {
                index = LowerBound(key.Time);
                Keys.Insert(index, copy);
            }
            return index;
        }

        // The two starter moves create ordinary, editable keys. They can only
        // populate an empty track and stop at the current out point.
        public bool StartMove(float time,int actor,bool orbit,Func<FilmKey,FilmKey> resolve)
        {
            if(Keys.Count!=0 || actor<0 || actor>=actorCount || time<In || Out-time<.2f)return false;
            In=time;
            Out=Math.Min(Out,time+(orbit?5:3));
            int segments=orbit?6:1;
            for(int i=0;i<=segments;i++)
            {
                float u=(float)i/segments;
                float yaw=orbit? -90+180*u : -12;
                float angle=yaw*MathF.PI/180;
                float distance=orbit?3.4f:4.8f-3.3f*u;
                float height=orbit?.85f:.26f*distance;
                var key=new FilmKey{
                    Actor=actor,Mount=FilmMount.Body,Time=i==segments?Out:In+(Out-In)*u,
                    Position=new Vector3(-distance*MathF.Sin(angle),height,-distance*MathF.Cos(angle)),
                    Yaw=yaw,Pitch=MathF.Atan2(height,distance)*180/MathF.PI,Fov=orbit?50:58-12*u};
                var pose=resolve(key);
                key.FallbackPosition=pose.Position;
                key.FallbackYaw=pose.Yaw;
                key.FallbackPitch=pose.Pitch;
                key.FallbackRoll=pose.Roll;
                Put(key);
            }
            return true;
        }

        // The left key owns the transition. Resolve both ends in the *same* replay
        // pose so that holding an attached key continues to follow a moving actor.
        public FilmKey Sample(float time, Func<FilmKey, FilmKey> resolve)
        {
            if (Keys.Count == 0) return null;
            int right = LowerBound(time);
            int left = right == 0 || (right < Keys.Count && Keys[right].Time == time) ? right : right - 1;
            FilmKey World(int i) => resolve == null ? Keys[i] : resolve(Keys[i]);
            var a = World(left);
            var result = Keys[left].Clone();
            result.Time = time;
            if (right == left || right == Keys.Count || result.Curve == FilmCurve.Cut)
            {
                result.Position = a.Position;
                result.Yaw = a.Yaw;
                result.Pitch = a.Pitch;
                result.Roll = a.Roll;
                result.Fov = a.Fov;
                return result;
            }

            var b = World(right);
            float span = Keys[right].Time - Keys[left].Time;
            float u = (time - Keys[left].Time) / span;
            bool smooth = result.Curve == FilmCurve.Smooth;
            // A cut must not affect tangents on either side of the edit.
            bool before = smooth && left > 0 && Keys[left-1].Curve == FilmCurve.Smooth;
            bool after = smooth && right + 1 < Keys.Count && Keys[right].Curve == FilmCurve.Smooth;
            var p = before ? World(left-1) : a;
            var q = after ? World(right+1) : b;
            float prev = before ? Keys[left].Time - Keys[left-1].Time : span;
            float next = after ? Keys[right+1].Time - Keys[right].Time : span;
            float blend = smooth ? u*u*(3 - 2*u) : u;
            float h1 = span*u*(1-u)*(1-u), h2 = -span*u*u*(1-u);

            result.Position = Vector3.Lerp(a.Position, b.Position, blend);
            if (before) result.Position += h1 * Tangent(a.Position - p.Position, b.Position - a.Position, prev, span);
            if (after) result.Position += h2 * Tangent(b.Position - a.Position, q.Position - b.Position, span, next);
            result.Yaw = Channel(p.Yaw, a.Yaw, b.Yaw, q.Yaw);
            result.Pitch = Channel(p.Pitch, a.Pitch, b.Pitch, q.Pitch);
            result.Roll = Channel(p.Roll, a.Roll, b.Roll, q.Roll);
            result.Fov = Channel(p.Fov, a.Fov, b.Fov, q.Fov, false);
            return result;

            float Channel(float w, float x, float y, float z, bool angle = true)
            {
                float Difference(float v) => angle ? MathF.IEEERemainder(v, 360) : v;
                float delta = Difference(y - x);
                float value = x + blend * delta;
                if (before) value += h1 * Slope(Difference(x - w), delta, prev, span);
                if (after) value += h2 * Slope(delta, Difference(z - y), span, next);
                return value;
            }
        }

        // Hermite tangents in metres per second. Bound velocity at unevenly
        // spaced keys so a rapid move cannot launch the following slow shot.
        static Vector3 Tangent(Vector3 a, Vector3 b, float dtA, float dtB)
        {
            var velocity = (a + b) / (dtA + dtB);
            float cap = 2 * Math.Min(a.Length() / dtA, b.Length() / dtB);
            float speed = velocity.Length();
            return speed > cap ? velocity * (cap / speed) : velocity;
        }

        // Monotone cubic interpolation prevents FOV overshoot and angle reversals.
        static float Slope(float a, float b, float dtA, float dtB)
        {
            if (a*b <= 0) return 0;
            float wA = 2*dtB + dtA, wB = 2*dtA + dtB;
            return (wA + wB) / (wA*dtA/a + wB*dtB/b);
        }

        static InvalidDataException Invalid() => new(Language.Pick(
            "Не удалось прочитать проект FilmMaker. Проверьте film.json.",
            "Cannot read the FilmMaker project. Check film.json."));

        void Validate()
        {
            if (Version != 1 || string.IsNullOrEmpty(RaidId) || Keys == null ||
                !(In >= 0 && (Out > In || duration == 0 && Out == 0 && In == 0) && Out <= duration) ||
                !(Speed >= .05f && Speed <= 8) || Fps is not (24 or 30 or 60) ||
                Width is < 16 or > 8192 || Height is < 16 or > 8192 || (Width | Height) % 2 != 0)
                throw Invalid();
            static bool Number(float value) => Math.Abs(value) < 1e6f;
            static bool Position(Vector3 v) => Number(v.X) && Number(v.Y) && Number(v.Z);
            float previous = -1;
            foreach (var key in Keys)
            {
                if (key == null || !(key.Time >= 0 && key.Time <= duration && key.Time - previous > Tolerance) ||
                    !Enum.IsDefined(key.Mount) || !Enum.IsDefined(key.Curve) ||
                    key.WeaponFrame!=default && !(MathF.Abs(key.WeaponFrame.LengthSquared()-1)<.01f) ||
                    key.Actor < -1 || key.Actor >= actorCount || (key.Actor == -1) != (key.Mount == FilmMount.Free) ||
                    !(key.Fov >= 1 && key.Fov <= 179) || !Position(key.Position) || !Position(key.FallbackPosition) ||
                    !Number(key.Yaw) || !Number(key.Pitch) || !Number(key.Roll) ||
                    !Number(key.FallbackYaw) || !Number(key.FallbackPitch) || !Number(key.FallbackRoll)) throw Invalid();
                previous = key.Time;
            }
        }

        static string ProjectPath(string directory)
        {
            string path = Path.Combine(directory, FileName);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw Invalid();
            return path;
        }

        public static FilmProject Load(string directory, string raidId, float duration, int actorCount)
        {
            string path = ProjectPath(directory);
            FilmProject project;
            if (!File.Exists(path)) project = new FilmProject { RaidId = raidId, Out = duration };
            else
            {
                using var input = File.OpenRead(path);
                if (input.Length > MaxBytes) throw Invalid();
                try { project = JsonSerializer.Deserialize<FilmProject>(input, Settings); }
                catch (JsonException) { throw Invalid(); }
                if (project == null || project.RaidId != raidId) throw Invalid();
            }
            project.duration = duration;
            project.actorCount = actorCount;
            project.Validate();
            return project;
        }

        public void Save(string directory)
        {
            Validate();
            string path = ProjectPath(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                {
                    JsonSerializer.Serialize(output, this, Settings);
                    if (output.Length > MaxBytes) throw Invalid();
                    output.Flush(true);
                }
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}

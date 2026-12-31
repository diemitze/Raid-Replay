using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace RaidReplay
{
    internal enum HitKind : byte { Bullet, Fragment, Strike, Blast }

    internal sealed class HitRecord
    {
        public const int Parts = 7;
        public float Time;
        public int Victim, Part;
        public int ShooterActor = -1;
        public HitKind Kind;
        public string Shooter, AmmoId, Ammo;
        public int BaseDamage = -1, Penetration = -1;
        public Vector3? Point, Direction;
        public Pose Pose, ShooterPose;
        public float[] Loss;
        public bool Lethal;
        internal HitRecord Copy() => (HitRecord)MemberwiseClone();

        public float Total
        {
            get
            {
                if (Loss == null) return -1;
                float sum = 0;
                foreach (float n in Loss) sum += n;
                return sum;
            }
        }

        // HP removed by this one call, including redistribution from a destroyed part.
        // Leave the entire breakdown unknown when either reading is unavailable.
        public void Measure(float[] before, float[] after)
        {
            Loss = null;
            if (before?.Length != Parts || after?.Length != Parts) return;
            var loss = new float[Parts];
            for (int i = 0; i < Parts; i++)
            {
                if (!(Math.Abs(before[i]) < 1e6f && Math.Abs(after[i]) < 1e6f)) return;
                loss[i] = Math.Max(0, before[i] - Math.Max(0, after[i]));
            }
            Loss = loss;
        }
    }

    // Only opened for the selected raid. Missing file = no hit data, even when
    // the old recording has kills and trajectories. An empty file with a valid
    // header means capture was available but there were no hits.
    internal sealed class HitTape
    {
        const int Signature = 0x31485252; // RRH1
        internal const string FileName = "hits.rr";
        internal const int Limit = 50000;
        internal readonly List<HitRecord> Events = new();
        readonly int local;
        public int Incoming
        {
            get
            {
                int count = 0;
                foreach (var hit in Events) if (IsIncoming(hit)) count++;
                return count;
            }
        }
        public HitTape(int local) => this.local = local;
        public bool IsIncoming(HitRecord hit) => hit.Victim == local;

        // A remote player's HP changes later, on their machine. Never infer HP
        // loss from predicted damage or from the next replicated health update.
        public int FikaCount { get; private set; }
        readonly Dictionary<int, HitRecord> lastFikaHit = new();

        public static bool Accept(bool fromFika, bool observed, bool localVictim, bool localShooter)
        {
            if (localVictim) return !fromFika;
            // Only one source per victim. Do not merge pellets by time or position.
            return localShooter && observed == fromFika;
        }

        public bool Append(HitRecord hit, bool fromFika)
        {
            if (Events.Count >= Limit) return false;
            if (fromFika)
            {
                hit.ShooterActor = local;
                lastFikaHit[hit.Victim] = hit;
                FikaCount++;
            }
            Events.Add(hit);
            return true;
        }

        public void ConfirmFikaKill(int victim, int part, Vector3? point)
        {
            if (!lastFikaHit.Remove(victim, out var hit) || hit.Part != part ||
                hit.Point is not Vector3 p || point is not Vector3 q) return;
            if (p.x == q.x && p.y == q.y && p.z == q.z) hit.Lethal = true;
        }

        public static int ShooterIndex(RaidInfo raid, HitRecord hit)
        {
            if (hit.Victim != raid.LocalActor) return raid.LocalActor;
            if (hit.ShooterActor >= 0) return hit.ShooterActor;
            if (string.IsNullOrWhiteSpace(hit.Shooter)) return -1;
            int match = -1;
            for (int i = 0; i < raid.Actors.Count; i++)
            {
                if (raid.Actors[i]?.Name != hit.Shooter) continue;
                if (match >= 0) return -1;
                match = i;
            }
            return match;
        }

        static void WriteText(BinaryWriter w, string text)
        {
            text ??= "";
            var bytes = Encoding.UTF8.GetBytes(text.Length > 256 ? text.Substring(0, 256) : text);
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        static string ReadText(BinaryReader r)
        {
            int length = Codec.Count(r.ReadUInt16(), 1024);
            var data = r.ReadBytes(length);
            if (data.Length != length) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(data);
        }

        public void Save(string directory)
        {
            using var w = new BinaryWriter(File.Open(Path.Combine(directory, FileName), FileMode.CreateNew));
            w.Write(0x33485252); // RRH3 can keep both precise rigs at the hit instant.
            w.Write(Codec.Count(Events.Count, Limit));
            foreach (var hit in Events)
            {
                w.Write(hit.Time);
                w.Write(hit.Victim);
                w.Write(hit.ShooterActor);
                w.Write((byte)hit.Part);
                w.Write((byte)hit.Kind);
                w.Write(hit.Lethal);
                WriteText(w, hit.Shooter);
                WriteText(w, hit.AmmoId);
                WriteText(w, hit.Ammo);
                w.Write(hit.BaseDamage);
                w.Write(hit.Penetration);
                w.Write(hit.Loss != null);
                if (hit.Loss != null)
                    for (int i = 0; i < HitRecord.Parts; i++) w.Write(hit.Loss[i]);
                w.Write(hit.Point.HasValue);
                if (hit.Point.HasValue) Codec.Put(w, hit.Point.Value);
                w.Write(hit.Direction.HasValue);
                if (hit.Direction.HasValue) Codec.Put(w, hit.Direction.Value);
                w.Write(hit.Pose != null);
                if (hit.Pose != null)
                {
                    var frame=new Frame { Time = hit.Time, Poses = { hit.Pose } };
                    if(hit.ShooterPose!=null)frame.Poses.Add(hit.ShooterPose);
                    Codec.Encode(w,frame);
                }
            }
        }

        public static HitTape Load(string directory, RaidInfo raid)
        {
            var file = new FileInfo(Path.Combine(directory, FileName));
            if (!file.Exists) return null;
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length > 128L*1024*1024)
                throw new InvalidDataException(FileName);
            using var r = new BinaryReader(file.OpenRead());
            int version = r.ReadInt32();
            if (version is not (Signature or 0x32485252 or 0x33485252)) throw new InvalidDataException(FileName);
            var tape = new HitTape(raid.LocalActor);
            int count = Codec.Count(r.ReadInt32(), Limit);
            for (int n = 0; n < count; n++)
            {
                var hit = new HitRecord {
                    Time = Codec.Number(r), Victim = Codec.Count(r.ReadInt32(), raid.Actors.Count-1),
                    ShooterActor = version == Signature ? -1 : r.ReadInt32(),
                    Part = Codec.Count(r.ReadByte(), HitRecord.Parts-1),
                    Kind = (HitKind)Codec.Count(r.ReadByte(), (int)HitKind.Blast),
                    Lethal = r.ReadBoolean(), Shooter = ReadText(r), AmmoId = ReadText(r), Ammo = ReadText(r),
                    BaseDamage = r.ReadInt32(), Penetration = r.ReadInt32()
                };
                if (hit.ShooterActor < -1 || hit.ShooterActor >= raid.Actors.Count ||
                    hit.Time < 0 || hit.Time >= 86400 || raid.Actors[hit.Victim] == null ||
                    hit.BaseDamage < -1 || hit.Penetration < -1) throw new InvalidDataException(FileName);
                if (r.ReadBoolean())
                {
                    hit.Loss = new float[HitRecord.Parts];
                    for (int i = 0; i < hit.Loss.Length; i++)
                    {
                        hit.Loss[i] = Codec.Number(r);
                        if (hit.Loss[i] < 0) throw new InvalidDataException(FileName);
                    }
                }
                if (r.ReadBoolean()) hit.Point = Codec.Get(r);
                if (r.ReadBoolean()) hit.Direction = Codec.Get(r);
                if (r.ReadBoolean())
                {
                    var frame = Codec.Decode(r);
                    if (frame.Time != hit.Time || (frame.Poses.Count!=1 && !(version==0x33485252 && frame.Poses.Count==2)))
                        throw new InvalidDataException(FileName);
                    var p = frame.Poses[0];
                    if (p.Actor != hit.Victim || p.ModelId is < 0 or > 4100 || p.BonePositions.Length < 29)
                        throw new InvalidDataException(FileName);
                    hit.Pose = p;
                    if(frame.Poses.Count==2)
                    {
                        var other=frame.Poses[1];
                        if(other.Actor!=ShooterIndex(raid,hit) || other.Actor==p.Actor || other.ModelId is <0 or >4100 ||
                            other.BonePositions.Length<29)throw new InvalidDataException(FileName);
                        hit.ShooterPose=other;
                    }
                }
                tape.Events.Add(hit);
            }
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException(FileName);
            return tape;
        }
    }
}

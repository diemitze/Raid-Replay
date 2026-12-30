using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;
using System.Text.Json;

namespace RaidReplay
{
    // One seekable chunk per second. No UnityEngine.Object or EFT reference crosses the worker boundary.
    internal static class Codec
    {
        public const int Magic = 0x31505252;
        public static void Put(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        public static Vector3 Get(BinaryReader r) => new Vector3 { x=Number(r), y=Number(r), z=Number(r) };
        internal static float Number(BinaryReader r)
        {
            var v = r.ReadSingle();
            if (!(Math.Abs(v) < 1e6f)) throw new InvalidDataException(Language.Pick("Недопустимая координата.", "Invalid coordinate."));
            return v;
        }
        static short Pack(float v) => (short)Math.Min(32767, Math.Max(-32767, Math.Round(v)));
        static void Rel(BinaryWriter w, Vector3 v, Vector3 origin)
        {
            w.Write(Pack((v.x-origin.x)*1000)); w.Write(Pack((v.y-origin.y)*1000)); w.Write(Pack((v.z-origin.z)*1000));
        }
        static Vector3 Rel(BinaryReader r, Vector3 o) => new Vector3 {
            x=o.x+r.ReadInt16()*.001f, y=o.y+r.ReadInt16()*.001f, z=o.z+r.ReadInt16()*.001f };
        static void Put(BinaryWriter w, Quaternion q)
        {
            w.Write(Pack(q.x*32767)); w.Write(Pack(q.y*32767)); w.Write(Pack(q.z*32767)); w.Write(Pack(q.w*32767));
        }
        static Quaternion Rotation(BinaryReader r)
        {
            float x=r.ReadInt16(), y=r.ReadInt16(), z=r.ReadInt16(), w=r.ReadInt16();
            var d = (float)Math.Sqrt(x*x+y*y+z*z+w*w);
            return d < .1f ? new Quaternion {w=1} : new Quaternion {x=x/d,y=y/d,z=z/d,w=w/d};
        }
        public static int Count(int n,int max)
        {
            if(n<0 || n>max) throw new InvalidDataException(Language.Pick("Повреждён размер блока записи.", "Corrupt recording block size."));
            return n;
        }
        public static void Encode(BinaryWriter w, Frame f)
        {
            w.Write(f.Time);
            w.Write((ushort)Count(f.Poses.Count,512));
            foreach(var p in f.Poses)
            {
                w.Write((ushort)Count(p.Actor,4095)); w.Write(p.Alive); w.Write(p.ModelId);
                Put(w,p.Position); Put(w,p.Rotation); Rel(w,p.Eye,p.Position); Put(w,p.Look);
                w.Write(Pack(p.Fov*100));
                int j = Count(p.Joints?.Length ?? 0,64);
                // Optional six-byte tail in the counted joint array. 1.0.0 skips it as
                // an unused 19th point, so a rollback can still play a new recording.
                bool motion=j==18 && p.Stance is >=0 and <=1;
                w.Write((byte)((motion ? 19 : j) | (p.HandsBusy ? 128 : 0)));
                for(int i=0;i<j;i++) Rel(w,p.Joints[i],p.Position);
                if(motion)
                {
                    w.Write((short)0x5252);
                    w.Write(Pack(p.Stance*1000));
                    w.Write((short)((p.Prone?1:0)|(p.Sprint?2:0)|(p.Imitation?4:0)));
                }
                int n=Count(p.BonePositions?.Length ?? 0,96);
                w.Write((byte)n);
                for(int i=0;i<n;i++) { Rel(w,p.BonePositions[i],p.Position); Put(w,p.BoneRotations[i]); }
            }
        }
        public static Frame Decode(BinaryReader r,bool deathsOnly=false,MotionIndex motion=null)
        {
            var f=new Frame{Time=Number(r)};
            int count=Count(r.ReadUInt16(),512);
            for(int k=0;k<count;k++)
            {
                int actor=Count(r.ReadUInt16(),4095);
                bool alive=r.ReadBoolean();
                int modelId=r.ReadInt32();
                if(deathsOnly && alive)
                {
                    // Absolute position, rotation, relative eye, look, FOV; then joints and bones.
                    var stream=r.BaseStream;
                    long start=stream.Position;
                    stream.Position+=12+8+6+8+2;
                    int joints=Count(r.ReadByte() & 127,64);
                    stream.Position+=6*joints;
                    int bones=Count(r.ReadByte(),96);
                    long rig=stream.Position;
                    stream.Position+=14*bones;
                    if(stream.Position>stream.Length) throw new EndOfStreamException();
                    if(motion!=null && actor!=motion.LocalActor && bones>=29 && modelId>=0)
                    {
                        // Sample only the movement state and six points for the background scan.
                        stream.Position=start;
                        var root=Get(r);
                        var facing=Rotation(r);
                        float stance=-1;
                        int state=0;
                        if(joints==19)
                        {
                            stream.Position=rig-7;
                            if(r.ReadInt16()==0x5252)
                            {
                                stance=Math.Clamp(r.ReadInt16()*.001f,0,1);
                                state=r.ReadInt16();
                            }
                        }
                        Vector3 Point(int index) { stream.Position=rig+14*index; return Rel(r,default); }
                        motion.Add(actor,modelId,f.Time,root,facing,stance,state,Point(0),Point(6),Point(15),Point(16),Point(26),Point(27));
                        stream.Position=rig+14*bones;
                    }
                    continue;
                }
                var p=new Pose{Actor=actor,Alive=alive,ModelId=modelId};
                p.Position=Get(r); p.Rotation=Rotation(r); p.Eye=Rel(r,p.Position); p.Look=Rotation(r);
                p.Fov=r.ReadInt16()*.01f;
                int flags=r.ReadByte(); p.HandsBusy=(flags & 128)!=0;
                int j=Count(flags & 127,64);
                if(j==19)
                {
                    long start=r.BaseStream.Position;
                    r.BaseStream.Position+=18*6;
                    if(r.ReadInt16()==0x5252)
                    {
                        j=18;
                        p.Stance=Math.Clamp(r.ReadInt16()*.001f,0,1);
                        int state=r.ReadInt16();
                        p.Prone=(state&1)!=0; p.Sprint=(state&2)!=0; p.Imitation=(state&4)!=0;
                    }
                    r.BaseStream.Position=start;
                }
                p.Joints=new Vector3[j];
                for(int i=0;i<j;i++) p.Joints[i]=Rel(r,p.Position);
                if(p.Stance>=0)r.BaseStream.Position+=6;
                int n=Count(r.ReadByte(),96);
                p.BonePositions=new Vector3[n]; p.BoneRotations=new Quaternion[n];
                for(int i=0;i<n;i++) { p.BonePositions[i]=Rel(r,p.Position); p.BoneRotations[i]=Rotation(r); }
                f.Poses.Add(p);
            }
            return f;
        }
    }

    internal sealed class Library
    {
        readonly string root;
        readonly Action<string> warn;
        readonly Action<string, Exception> report;
        const string Meta="raid.json", Star="favorite.rr";
        static readonly HashSet<string> RecordingFiles=new(StringComparer.OrdinalIgnoreCase){"frames.rr","shots.rr","models.rr","effects.rr","doors.rr","grenades.rr",HitTape.FileName,Meta,Star};
        internal static readonly JsonSerializerOptions Settings=new JsonSerializerOptions
        {
            MaxDepth=48, IncludeFields=true
        };
        public Library(string dir, Action<string> log, Action<string, Exception> report=null)
        {
            root=Path.GetFullPath(dir);
            Directory.CreateDirectory(root);
            if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)
                throw new IOException(Language.Pick("Ссылка вместо папки профиля.", "Unexpected link in place of profile folder."));
            warn=log;
            this.report=report;
        }
        public string Folder(RaidInfo info)
        {
            if(!Guid.TryParseExact(info.Id,"N",out var id) || info.Id!=id.ToString("N")) throw new InvalidDataException(Language.Pick("Некорректный номер рейда.", "Invalid raid ID."));
            string path=Path.Combine(root,info.Id);
            if(Directory.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new IOException(Language.Pick("Ссылка вместо каталога рейда.", "Unexpected link in place of raid folder."));
            return path;
        }
        public List<RaidInfo> All()
        {
            var items=new List<RaidInfo>();
            int incomplete=0, rejected=0;
            foreach(string dir in Directory.GetDirectories(root))
            {
                try
                {
                    if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out _) || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0) continue;
                    var file=new FileInfo(Path.Combine(dir,Meta));
                    if(!file.Exists){incomplete++;continue;}
                    if(file.Length>16*1024*1024 || (file.Attributes&FileAttributes.ReparsePoint)!=0){rejected++;continue;}
                    var data=JsonSerializer.Deserialize<RaidInfo>(File.ReadAllText(file.FullName),Settings);
                    if(data==null || data.Version!=1 || Folder(data)!=dir || data.Actors==null || data.Actors.Count>4096 ||
                       data.LocalActor<0 || data.LocalActor>=data.Actors.Count || data.Actors[data.LocalActor]==null || !(data.Duration>=0 && data.Duration<86400) ||
                       data.Equipment==null || data.Kills==null || data.Map==null || data.Result==null){rejected++;continue;}
                    data.Kills.RemoveAll(k => k == null || !(k.Time >= 0 && k.Time < 86400));
                    data.Kills.Sort((a, b) => a.Time.CompareTo(b.Time));
                    data.Favorite=IsFavorite(dir);
                    items.Add(data);
                }
                catch(Exception e){report?.Invoke("Archive metadata skipped",e);warn("Пропуск записи "+Path.GetFileName(dir)+": "+e.Message);}
            }
            if(incomplete+rejected>0)report?.Invoke($"Archive skipped | missing raid.json={incomplete} invalid={rejected}",null);
            items.Sort((a,b)=>b.Ended.CompareTo(a.Ended));
            return items;
        }
        // A separate marker works with older raids and never rewrites the gear snapshot.
        static bool IsFavorite(string dir)
        {
            try { File.GetAttributes(Path.Combine(dir,Star)); return true; }
            catch(FileNotFoundException) { return false; }
        }
        public void SetFavorite(RaidInfo raid,bool value)
        {
            string dir=Folder(raid);
            if(!File.Exists(Path.Combine(dir,Meta)))
                throw new FileNotFoundException(Language.Pick("Запись больше не доступна.", "Recording no longer available."));
            string path=Path.Combine(dir,Star);
            if(!value)File.Delete(path);
            else if(!IsFavorite(dir))File.Open(path,FileMode.CreateNew,FileAccess.Write).Dispose();
            raid.Favorite=value;
        }
        // All() is newest first. Reserve one slot for the raid that is starting.
        public int TrimForNext(int limit)
        {
            if(limit<=0)return 0;
            var items=All();
            items.RemoveAll(item=>item.Favorite);
            int removed=0;
            for(int i=items.Count-1;i>=limit-1;i--)
            {
                if(IsFavorite(Folder(items[i])))continue;
                Delete(items[i]);
                removed++;
            }
            return removed;
        }
        // Match the files Delete owns, including older recordings and favorites.
        // Read directory metadata only. Never follow links or include user files.
        public long? RecordingBytes(RaidInfo[] raids)
        {
            long bytes=0;
            try
            {
                foreach(var raid in raids)
                {
                    var folder=new DirectoryInfo(Folder(raid));
                    foreach(var file in folder.EnumerateFiles())
                    {
                        if(!RecordingFiles.Contains(file.Name))continue;
                        if((file.Attributes&FileAttributes.ReparsePoint)!=0)return null;
                        bytes=checked(bytes+file.Length);
                    }
                }
                return bytes;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or OverflowException)
            {
                return null;
            }
        }

        public void Delete(RaidInfo data)
        {
            string dir=Folder(data);
            if(!Directory.Exists(dir)) return;
            // Catch locked or read-only files before removing any part of the recording.
            foreach(string name in RecordingFiles)
            {
                string path=Path.Combine(dir,name);
                if(!File.Exists(path) && !Directory.Exists(path))continue;
                if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly|FileAttributes.Directory))!=0)
                    throw new IOException(Language.Pick("Один из файлов записи защищён от удаления.", "A recording file is protected from deletion."));
                using var check=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
            }
            foreach(string name in RecordingFiles)File.Delete(Path.Combine(dir,name));
            if(Directory.GetFileSystemEntries(dir).Length==0) Directory.Delete(dir,false);
        }
        public static bool HasRoom(string path) => new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace > 2L*1024*1024*1024;
        public static void Commit(string dir,RaidInfo info)
        {
            using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"shots.rr"))))
            {
                w.Write(Codec.Magic); w.Write(info.Shots.Count);
                foreach(var shot in info.Shots)
                {
                    w.Write(shot.Actor); w.Write(shot.Time);
                    w.Write((ushort)Codec.Count(shot.Points.Length,256));
                    foreach(var v in shot.Points) Codec.Put(w,v);
                }
            }
            string part=Path.Combine(dir,"raid.part");
            File.WriteAllText(part,JsonSerializer.Serialize(info,Settings));
            File.Move(part,Path.Combine(dir,Meta));
        }
        public List<Shot> Shots(RaidInfo data)
        {
            var shots=new List<Shot>();
            using(var r=new BinaryReader(File.OpenRead(Path.Combine(Folder(data),"shots.rr"))))
            {
                if(r.ReadInt32()!=Codec.Magic) throw new InvalidDataException(Language.Pick("Формат выстрелов не поддерживается.", "Unsupported shot format."));
                int count=Codec.Count(r.ReadInt32(),500000);
                for(int i=0;i<count;i++)
                {
                    var s=new Shot{Actor=r.ReadInt32(),Time=r.ReadSingle(),Points=new Vector3[Codec.Count(r.ReadUInt16(),256)]};
                    for(int j=0;j<s.Points.Length;j++) s.Points[j]=Codec.Get(r);
                    if(s.Points.Length>=2 && s.Time>=0 && s.Time<=data.Duration+1) shots.Add(s);
                }
            }
            shots.Sort((a,b)=>a.Time.CompareTo(b.Time));
            return shots;
        }
    }

    internal sealed class RecordingSpaceException : IOException
    {
        internal RecordingSpaceException(string message) : base(message) {}
    }

    internal sealed class TapeWriter : IDisposable
    {
        readonly string folder;
        readonly BlockingCollection<Frame> queue=new BlockingCollection<Frame>(180);
        readonly Thread worker;
        volatile Exception error;
        bool closed;
        public int Frames {get;private set;}
        public float LastTime {get;private set;}
        public TapeWriter(string dir)
        {
            folder=dir;
            if(!Library.HasRoom(dir)) throw new RecordingSpaceException(Language.Pick("Для записи нужно больше 2 ГБ свободного места.", "Recording requires over 2 GB of free space."));
            Directory.CreateDirectory(dir);
            worker=new Thread(Run){Name="RaidReplay IO",IsBackground=true};
            worker.Start();
        }
        public bool Add(Frame frame)
        {
            if(error!=null) throw new IOException(Language.Pick("Запись остановлена.", "Recording stopped."),error);
            if(closed || (Frames>0 && frame.Time<=LastTime) || !queue.TryAdd(frame)) return false;
            Frames++; LastTime=frame.Time; return true;
        }
        void Run()
        {
            try
            {
                using(var file=new FileStream(Path.Combine(folder,"frames.rr"),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
                using(var tape=new BinaryWriter(file))
                using(var memory=new MemoryStream())
                using(var block=new BinaryWriter(memory))
                {
                    tape.Write(Codec.Magic);
                    float start=0, check=0;
                    int count=0;
                    void Flush()
                    {
                        if(count==0) return;
                        tape.Write(start); tape.Write(count); tape.Write((int)memory.Length);
                        long offset=file.Position;
                        tape.Write(0);
                        using(var z=new DeflateStream(file,System.IO.Compression.CompressionLevel.Fastest,true)) memory.WriteTo(z);
                        long end=file.Position;
                        file.Position=offset; tape.Write((int)(end-offset-4)); file.Position=end;
                        memory.SetLength(0); count=0;
                    }
                    foreach(var frame in queue.GetConsumingEnumerable())
                    {
                        if(frame.Time>=check)
                        {
                            if(!Library.HasRoom(folder)) throw new RecordingSpaceException(Language.Pick("Осталось мало места для записи.", "Low disk space."));
                            check=frame.Time+10;
                        }
                        if(frame.Time-start>=1 || count>=90 || memory.Length>=4*1024*1024) Flush();
                        if(count==0) start=frame.Time;
                        Codec.Encode(block,frame); count++;
                    }
                    Flush();
                }
            }
            catch(Exception e){error=e;}
        }
        public void Dispose()
        {
            if(closed) return;
            closed=true; queue.CompleteAdding(); worker.Join(); queue.Dispose();
            if(error!=null) throw new IOException(Language.Pick("Ошибка записи рейда", "Raid recording failed"),error);
        }
    }

    internal sealed class BodyTimeline
    {
        internal const float Lifetime=60f;
        internal sealed class Body
        {
            public float Start,LastTime;
            public Pose Last;
            public bool Visible(float time) => time>=Start && time<Start+Lifetime;
            public bool HasFall => LastTime>Start && HasHead(Last) &&
                Last.BonePositions[6].y-Last.Position.y<.85f;
        }
        static bool HasHead(Pose pose)
        {
            if(pose.BonePositions==null || pose.BonePositions.Length<=6)return false;
            var head=pose.BonePositions[6];
            return head.x!=pose.Position.x || head.y!=pose.Position.y || head.z!=pose.Position.z;
        }
        public readonly Dictionary<int,Body> Bodies=new();
        public void Add(float time,Pose pose)
        {
            if(pose.Alive)return;
            if(!Bodies.TryGetValue(pose.Actor,out var body))
                Bodies.Add(pose.Actor,body=new Body{Start=time});
            if(body.Last!=null && (pose.ModelId<0 || !HasHead(pose))) return;
            body.LastTime=time;
            body.Last=pose;
        }
    }

    internal sealed class TapeReader : IDisposable
    {
        struct Chunk { public float Start; public int Frames,Raw,Size; public long Offset; }
        readonly List<Chunk> index=new List<Chunk>();
        readonly BinaryReader reader;
        int cached=-1, nextId=-1;
        Frame[] block, next;
        public TapeReader(string dir)
        {
            reader=new BinaryReader(File.OpenRead(Path.Combine(dir,"frames.rr")));
            try
            {
                var stream=reader.BaseStream;
                if(reader.ReadInt32()!=Codec.Magic) throw new InvalidDataException(Language.Pick("Неизвестный формат записи.", "Unknown recording format."));
                while(stream.Position<stream.Length)
                {
                    var c=new Chunk{Start=reader.ReadSingle(),Frames=Codec.Count(reader.ReadInt32(),90),
                        Raw=Codec.Count(reader.ReadInt32(),8<<20), Size=Codec.Count(reader.ReadInt32(),9<<20), Offset=stream.Position};
                    if(c.Frames==0 || c.Size==0 || c.Offset+c.Size>stream.Length || !(c.Start>=0 && c.Start<86400) ||
                       (index.Count>0 && c.Start<=index[index.Count-1].Start) || index.Count>=100000) throw new InvalidDataException(Language.Pick("Повреждён индекс записи.", "Corrupt recording index."));
                    index.Add(c);
                    stream.Position+=c.Size;
                }
                if(index.Count==0) throw new InvalidDataException(Language.Pick("В записи нет кадров.", "No frames in recording."));
            }
            catch { Dispose(); throw; }
        }
        internal MotionIndex Motion;
        Frame[] Read(int i)
        {
            var frames=DecodeChunk(i,false);
            if(Motion!=null)
                foreach(var frame in frames)
                    foreach(var pose in frame.Poses)Motion.Apply(frame.Time,pose);
            return frames;
        }
        Frame[] DecodeChunk(int i,bool deathsOnly,MotionIndex motion=null)
        {
            var c=index[i];
            reader.BaseStream.Position=c.Offset;
            var raw=new byte[c.Raw];
            using(var z=new DeflateStream(new MemoryStream(reader.ReadBytes(c.Size)),CompressionMode.Decompress))
            {
                for(int n=0;n<raw.Length;)
                {
                    int got=z.Read(raw,n,raw.Length-n);
                    if(got==0) throw new InvalidDataException(Language.Pick("Оборванный кадр.", "Incomplete frame."));
                    n+=got;
                }
            }
            var frames=new Frame[c.Frames];
            using(var r=new BinaryReader(new MemoryStream(raw)))
            {
                for(int k=0;k<frames.Length;k++)
                {
                    frames[k]=Codec.Decode(r,deathsOnly,motion);
                    if(k==0 ? frames[k].Time!=c.Start : frames[k].Time<=frames[k-1].Time) throw new InvalidDataException(Language.Pick("Неверное время кадра.", "Invalid frame time."));
                }
            }
            return frames;
        }
        public static BodyTimeline ReadDeaths(string directory,CancellationToken cancel,MotionIndex motion=null)
        {
            var result=new BodyTimeline();
            using var tape=new TapeReader(directory);
            for(int i=0;i<tape.index.Count;i++)
            {
                cancel.ThrowIfCancellationRequested();
                foreach(var frame in tape.DecodeChunk(i,true,motion))
                    foreach(var pose in frame.Poses) result.Add(frame.Time,pose);
            }
            motion?.Finish();
            return result;
        }
        public void Seek(float time,out Frame a,out Frame b,out float alpha)
        {
            int lo=0, hi=index.Count;
            while(lo+1<hi) { int mid=(lo+hi)/2; if(index[mid].Start<=time) lo=mid; else hi=mid; }
            if(cached!=lo)
            {
                block=nextId==lo ? next : Read(lo); cached=lo;
                next=null; nextId=-1;
            }
            int j=0;
            while(j+1<block.Length && block[j+1].Time<=time) j++;
            a=block[j]; b=a;
            if(j+1<block.Length) b=block[j+1];
            else if(lo+1<index.Count)
            {
                if(next==null){next=Read(lo+1);nextId=lo+1;}
                b=next[0];
            }
            alpha=b.Time>a.Time ? Math.Min(1,Math.Max(0,(time-a.Time)/(b.Time-a.Time))) : 0;
        }
        public void Dispose()=>reader.Dispose();
    }
}

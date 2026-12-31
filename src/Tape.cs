using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using System.Text.Json;

namespace RaidReplay
{
    // One seekable chunk per second. No UnityEngine.Object or EFT reference crosses the worker boundary.
    internal static partial class Codec
    {
        public const int Magic = 0x31505252;
        // frames.rr with delta packed, Brotli compressed chunks. Magic is the old Deflate layout.
        public const int Packed = 0x4B505252;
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
            w.Write(Coarse(q.x)); w.Write(Coarse(q.y)); w.Write(Coarse(q.z)); w.Write(Coarse(q.w));
        }
        // Steps of 8 (about 0.01 degrees) drop animation noise that would not compress.
        static short Coarse(float v) => Pack(Math.Round(v*32767/8)*8);
        static short Pack(double v) => (short)Math.Min(32767, Math.Max(-32767, v));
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
            foreach(var p in f.Poses) Encode(w,p);
        }
        public static void Encode(BinaryWriter w, Pose p)
        {
                w.Write((ushort)Count(p.Actor,4095)); w.Write(p.Alive); w.Write(p.ModelId);
                Put(w,p.Position); Put(w,p.Rotation); Rel(w,p.Eye,p.Position); Put(w,p.Look);
                w.Write(Pack(p.Fov*100));
                if(p.Motion!=null) { WriteMotion(w,p); return; }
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
        public static Frame Decode(BinaryReader r,bool deathsOnly=false,bool compact=false)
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
                    stream.Position+=12+8+6+8+2;
                    int joints=r.ReadByte() & 127;
                    if(compact && joints==MotionTag) stream.Position=MotionEnd(r);
                    else
                    {
                        stream.Position+=6*Count(joints,64);
                        int bones=Count(r.ReadByte(),96);
                        stream.Position+=14*bones;
                        if(stream.Position>stream.Length) throw new EndOfStreamException();
                    }
                    continue;
                }
                var p=new Pose{Actor=actor,Alive=alive,ModelId=modelId};
                p.Position=Get(r); p.Rotation=Rotation(r); p.Eye=Rel(r,p.Position); p.Look=Rotation(r);
                p.Fov=r.ReadInt16()*.01f;
                int flags=r.ReadByte(); p.HandsBusy=(flags & 128)!=0;
                if(compact && (flags&127)==MotionTag)
                {
                    ReadMotion(r,p);
                    f.Poses.Add(p);
                    continue;
                }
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
        static readonly HashSet<string> RecordingFiles=new(StringComparer.OrdinalIgnoreCase){"frames.rr","shots.rr","models.rr","effects.rr","doors.rr","grenades.rr",HitTape.FileName,"lighting.rr",Meta,Star};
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
                    if(data==null || data.Version is not (1 or 2) || Folder(data)!=dir || data.Actors==null || data.Actors.Count>4096 ||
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
                string folder=Folder(items[i]);
                if(IsFavorite(folder))continue;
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
                BallisticEvents.Write(w,info.Shots);
            }
            string part=Path.Combine(dir,"raid.part");
            File.WriteAllText(part,JsonSerializer.Serialize(info,Settings));
            File.Move(part,Path.Combine(dir,Meta));
        }
        // Cleanup before a clip must not cost the clip.
        internal void TryTrim(int limit)
        {
            try { TrimForNext(limit); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                report?.Invoke("Auto cleanup",e);
                warn("Auto cleanup: "+e.Message);
            }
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
                    shots.Add(s);
                }
                BallisticEvents.Read(r,shots);
                shots.RemoveAll(s=>s.Points.Length<2 || !(s.Time>=0 && s.Time<=data.Duration+1));
            }
            shots.Sort((a,b)=>a.Time.CompareTo(b.Time));
            return shots;
        }
    }

    internal sealed class RecordingSpaceException : IOException
    {
        internal RecordingSpaceException(string message) : base(message) {}
    }

    internal sealed class Chunk
    {
        public float Start,End;
        public int Frames,Raw;
        public byte[] Data;
    }

    // A packed block is a table of frames followed by the pose records. Records of one actor and
    // size are stored as differences from the previous one, column by column.
    internal static class Blocks
    {
        public static byte[] Pack(List<(float time,List<byte[]> poses)> frames)
        {
            var output=new MemoryStream();
            var w=new BinaryWriter(output);
            var groups=new Dictionary<(int,int),List<byte[]>>();
            var order=new List<List<byte[]>>();
            foreach(var (time,poses) in frames)
            {
                w.Write(time); w.Write((ushort)poses.Count);
                foreach(var pose in poses)
                {
                    int actor=pose[0]|pose[1]<<8;
                    w.Write((ushort)actor); w.Write((ushort)pose.Length);
                    if(!groups.TryGetValue((actor,pose.Length),out var group))
                    {
                        groups.Add((actor,pose.Length),group=new List<byte[]>());
                        order.Add(group);
                    }
                    group.Add(pose);
                }
            }
            foreach(var group in order)
            {
                int length=group[0].Length;
                var diff=new byte[group.Count][];
                for(int k=0;k<diff.Length;k++) diff[k]=k==0 ? group[0] : Delta(group[k],group[k-1]);
                var column=new byte[group.Count];
                for(int i=0;i<length;i++)
                {
                    for(int k=0;k<column.Length;k++) column[k]=diff[k][i];
                    w.Write(column);
                }
            }
            w.Flush();
            return output.ToArray();
        }

        // Back to the plain layout that Codec.Decode reads.
        public static byte[] Unpack(byte[] block,int frames)
        {
            var r=new BinaryReader(new MemoryStream(block));
            var times=new float[frames];
            var records=new byte[frames][][];
            var groups=new Dictionary<(int,int),List<(int frame,int slot)>>();
            var order=new List<(int length,List<(int frame,int slot)> members)>();
            long total=0;
            for(int f=0;f<frames;f++)
            {
                times[f]=r.ReadSingle();
                int count=Codec.Count(r.ReadUInt16(),512);
                records[f]=new byte[count][];
                for(int slot=0;slot<count;slot++)
                {
                    int actor=r.ReadUInt16(), length=Codec.Count(r.ReadUInt16(),4096);
                    if((total+=length)>block.Length) throw new EndOfStreamException();
                    if(!groups.TryGetValue((actor,length),out var group))
                    {
                        groups.Add((actor,length),group=new List<(int,int)>());
                        order.Add((length,group));
                    }
                    group.Add((f,slot));
                }
            }
            foreach(var (length,members) in order)
            {
                var rows=new byte[members.Count][];
                for(int k=0;k<rows.Length;k++) rows[k]=new byte[length];
                int at=(int)r.BaseStream.Position;
                if((long)at+(long)length*rows.Length>block.Length) throw new EndOfStreamException();
                for(int i=0;i<length;i++)
                    for(int k=0;k<rows.Length;k++) rows[k][i]=block[at++];
                r.BaseStream.Position=at;
                for(int k=0;k<rows.Length;k++)
                {
                    if(k>0) Restore(rows[k],rows[k-1]);
                    records[members[k].frame][members[k].slot]=rows[k];
                }
            }
            if(r.BaseStream.Position!=block.Length) throw new InvalidDataException(Language.Pick("Повреждён блок записи.", "Corrupt recording block."));
            var output=new MemoryStream();
            var w=new BinaryWriter(output);
            for(int f=0;f<frames;f++)
            {
                w.Write(times[f]); w.Write((ushort)records[f].Length);
                foreach(var record in records[f]) w.Write(record);
            }
            w.Flush();
            return output.ToArray();
        }

        // Int16 lanes are aligned to the end of the record, where the bones are.
        static byte[] Delta(byte[] now,byte[] before)
        {
            var result=new byte[now.Length];
            int odd=now.Length & 1;
            if(odd==1) result[0]=(byte)(now[0]-before[0]);
            for(int i=odd;i<now.Length;i+=2)
            {
                short d=(short)((now[i]|now[i+1]<<8)-(before[i]|before[i+1]<<8));
                int zigzag=(d<<1)^(d>>15);
                result[i]=(byte)zigzag; result[i+1]=(byte)(zigzag>>8);
            }
            return result;
        }
        static void Restore(byte[] row,byte[] before)
        {
            int odd=row.Length & 1;
            if(odd==1) row[0]=(byte)(row[0]+before[0]);
            for(int i=odd;i<row.Length;i+=2)
            {
                int zigzag=row[i]|row[i+1]<<8;
                int value=(before[i]|before[i+1]<<8)+((zigzag>>1)^-(zigzag&1));
                row[i]=(byte)value; row[i+1]=(byte)(value>>8);
            }
        }

        public static byte[] Compress(byte[] raw)
        {
            var output=new MemoryStream();
            using(var z=new BrotliStream(output,System.IO.Compression.CompressionLevel.Optimal,true)) z.Write(raw,0,raw.Length);
            return output.ToArray();
        }
        public static byte[] Decompress(byte[] data,int size,bool packed)
        {
            var raw=new byte[size];
            var source=new MemoryStream(data);
            using Stream z=packed ? new BrotliStream(source,CompressionMode.Decompress) : new DeflateStream(source,CompressionMode.Decompress);
            for(int n=0;n<raw.Length;)
            {
                int got=z.Read(raw,n,raw.Length-n);
                if(got==0) throw new InvalidDataException(Language.Pick("Оборванный кадр.", "Incomplete frame."));
                n+=got;
            }
            return raw;
        }

        // Moves a buffered chunk so that the clip starts at zero.
        public static Chunk Shift(Chunk c,float offset)
        {
            var raw=Decompress(c.Data,c.Raw,true);
            int at=0;
            for(int f=0;f<c.Frames;f++)
            {
                BitConverter.TryWriteBytes(raw.AsSpan(at),BitConverter.ToSingle(raw,at)-offset);
                at+=6+4*BitConverter.ToUInt16(raw,at+4);
            }
            return new Chunk{Start=c.Start-offset,End=c.End-offset,Frames=c.Frames,Raw=c.Raw,Data=Compress(raw)};
        }
        public static void Write(BinaryWriter w,Chunk c)
        {
            w.Write(c.Start); w.Write(c.Frames); w.Write(c.Raw); w.Write(c.Data.Length); w.Write(c.Data);
        }
    }

    // Writes chunks to frames.rr, or keeps the newest ones in memory for clips.
    internal sealed class TapeWriter : IDisposable
    {
        sealed class Request { public float From; public Action<List<Chunk>> Done; }
        readonly string folder;
        readonly float keep;
        const int Backlog=180;
        // Unbounded so Hold and Take never block the game thread. Add limits the frames.
        readonly BlockingCollection<object> queue=new BlockingCollection<object>();
        readonly Thread worker;
        volatile Exception error;
        bool closed;
        public int Frames {get;private set;}
        public float LastTime {get;private set;}
        // End of the last chunk on disk, which is all that survives a failed write.
        public float SavedTime {get;private set;}
        public Exception Error=>error;
        public TapeWriter(string dir)
        {
            folder=dir;
            if(!Library.HasRoom(dir)) throw new RecordingSpaceException(Language.Pick("Для записи нужно больше 2 ГБ свободного места.", "Recording requires over 2 GB of free space."));
            Directory.CreateDirectory(dir);
            worker=new Thread(Run){Name="RaidReplay IO",IsBackground=true};
            worker.Start();
        }
        public TapeWriter(float keepSeconds)
        {
            keep=keepSeconds;
            worker=new Thread(Run){Name="RaidReplay IO",IsBackground=true};
            worker.Start();
        }
        public bool Add(Frame frame)
        {
            if(error!=null) throw new IOException(Language.Pick("Запись остановлена.", "Recording stopped."),error);
            if(closed || (Frames>0 && frame.Time<=LastTime) || queue.Count>=Backlog) return false;
            queue.Add(frame);
            Frames++; LastTime=frame.Time; return true;
        }
        // Buffered chunks from this time on are kept however old they are. Queued, so that
        // releasing a hold cannot overtake the Take before it.
        public void Hold(float from)
        {
            if(!closed) queue.Add(from);
        }
        // done runs on the writer thread with the chunks that reach back to from.
        public bool Take(float from,Action<List<Chunk>> done)
        {
            if(closed) return false;
            queue.Add(new Request{From=from,Done=done});
            return true;
        }
        void Run()
        {
            long good=0;
            try
            {
                using var tape=folder==null ? null : new BinaryWriter(new FileStream(Path.Combine(folder,"frames.rr"),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536));
                tape?.Write(Codec.Packed);
                using var memory=new MemoryStream();
                using var block=new BinaryWriter(memory);
                var pending=new List<(float time,List<byte[]> poses)>();
                var buffer=new List<Chunk>();
                int bytes=0;
                float check=0, hold=float.MaxValue;
                void Flush()
                {
                    if(pending.Count==0) return;
                    var raw=Blocks.Pack(pending);
                    var chunk=new Chunk{Start=pending[0].time,End=pending[pending.Count-1].time,Frames=pending.Count,Raw=raw.Length,Data=Blocks.Compress(raw)};
                    pending.Clear(); bytes=0;
                    if(tape!=null)
                    {
                        Blocks.Write(tape,chunk); tape.Flush();
                        good=tape.BaseStream.Position; SavedTime=chunk.End;
                        return;
                    }
                    buffer.Add(chunk);
                    float oldest=Math.Min(chunk.End-keep,hold);
                    while(buffer.Count>1 && buffer[1].Start<=oldest) buffer.RemoveAt(0);
                }
                void Handle(object item)
                {
                    if(item is Request request)
                    {
                        Flush();
                        request.Done(buffer.FindAll(c=>c.End>=request.From));
                        return;
                    }
                    if(item is float from) { hold=from; return; }
                    if(error!=null) return;
                    var frame=(Frame)item;
                    if(tape!=null && frame.Time>=check)
                    {
                        if(!Library.HasRoom(folder)) throw new RecordingSpaceException(Language.Pick("Осталось мало места для записи.", "Low disk space."));
                        check=frame.Time+10;
                    }
                    if(pending.Count>0 && (frame.Time-pending[0].time>=1 || pending.Count>=90 || bytes>=4*1024*1024)) Flush();
                    var poses=new List<byte[]>(Codec.Count(frame.Poses.Count,512));
                    foreach(var pose in frame.Poses)
                    {
                        memory.SetLength(0);
                        Codec.Encode(block,pose);
                        var record=memory.ToArray();
                        bytes+=record.Length;
                        poses.Add(record);
                    }
                    pending.Add((frame.Time,poses));
                }
                // A failure must not stop later clip requests from being served out of the buffer.
                foreach(var item in queue.GetConsumingEnumerable())
                {
                    try { Handle(item); }
                    catch(Exception e) { error??=e; pending.Clear(); bytes=0; }
                }
                if(error==null) Flush();
            }
            catch(Exception e){error??=e;}
            if(error==null || folder==null || good==0) return;
            // Drop a half written chunk so the rest still opens.
            try
            {
                using var file=new FileStream(Path.Combine(folder,"frames.rr"),FileMode.Open,FileAccess.Write);
                if(file.Length>good) file.SetLength(good);
            }
            catch(IOException) {}
        }
        public void Dispose()
        {
            if(closed) return;
            closed=true; queue.CompleteAdding(); worker.Join(); queue.Dispose();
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
        struct Entry { public float Start; public int Frames,Raw,Size; public long Offset; }
        readonly List<Entry> index=new List<Entry>();
        bool packed;
        readonly BinaryReader reader;
        // Long enough for the 15 s of hand history, so scrubbing does not decode it per actor.
        const int CacheSize=20;
        readonly Dictionary<int,Frame[]> cache=new Dictionary<int,Frame[]>();
        readonly List<int> recent=new List<int>();
        readonly string path;
        Task<Frame[]> ahead;
        int aheadId=-1;
        int cached=-1;
        Frame[] block;
        int sampleIndex;
        readonly bool compact;
        public TapeReader(string dir)
        {
            path=Path.Combine(dir,"frames.rr");
            reader=new BinaryReader(File.OpenRead(path));
            try
            {
                var stream=reader.BaseStream;
                int magic=reader.ReadInt32();
                packed=magic==Codec.Packed;
                compact=magic!=Codec.Magic;
                if(!packed && compact && magic!=Codec.MotionMagic) throw new InvalidDataException(Language.Pick("Неизвестный формат записи.", "Unknown recording format."));
                while(stream.Position<stream.Length)
                {
                    var c=new Entry{Start=reader.ReadSingle(),Frames=Codec.Count(reader.ReadInt32(),90),
                        Raw=Codec.Count(reader.ReadInt32(),8<<20), Size=Codec.Count(reader.ReadInt32(),9<<20), Offset=stream.Position};
                    if(c.Frames==0 || c.Size==0 || c.Offset+c.Size>stream.Length || !(c.Start>=0 && c.Start<86400) ||
                       (index.Count>0 && c.Start<=index[index.Count-1].Start) || index.Count>=100000) throw new InvalidDataException(Language.Pick("Повреждён индекс записи.", "Corrupt recording index."));
                    index.Add(c);
                    stream.Position+=c.Size;
                }
                if(index.Count==0) throw new InvalidDataException(Language.Pick("В записи нет кадров.", "No frames in recording."));
                // Early clip builds wrote packed Brotli tapes under the signature 2.0.0 uses for Deflate.
                if(magic==Codec.MotionMagic && !Inflates(index[0])) packed=true;
            }
            catch { Dispose(); throw; }
        }
        bool Inflates(Entry c)
        {
            reader.BaseStream.Position=c.Offset;
            try { Blocks.Decompress(reader.ReadBytes(c.Size),c.Raw,false); return true; }
            catch(InvalidDataException) { return false; }
        }
        Frame[] Get(int i)
        {
            if(cache.TryGetValue(i,out var frames))
            {
                if(recent[recent.Count-1]!=i) { recent.Remove(i); recent.Add(i); }
                return frames;
            }
            if(aheadId==i)
            {
                // A failed read ahead is repeated below, where the error reaches the viewer.
                try { frames=ahead.GetAwaiter().GetResult(); }
                catch(Exception) {}
                aheadId=-1; ahead=null;
            }
            frames??=DecodeChunk(i,false);
            Store(i,frames);
            return frames;
        }
        void Store(int i,Frame[] frames)
        {
            if(cache.ContainsKey(i)) return;
            if(recent.Count>=CacheSize) { cache.Remove(recent[0]); recent.RemoveAt(0); }
            cache.Add(i,frames);
            recent.Add(i);
        }
        void ReadAhead(int i)
        {
            if(i>=index.Count || cache.ContainsKey(i) || aheadId==i || ahead is {IsCompleted:false}) return;
            if(ahead is {IsCompletedSuccessfully:true}) Store(aheadId,ahead.Result);
            var c=index[i];
            aheadId=i;
            ahead=Task.Run(()=>
            {
                using var file=new BinaryReader(File.OpenRead(path));
                file.BaseStream.Position=c.Offset;
                return Decode(c,file.ReadBytes(c.Size),false);
            });
        }
        Frame[] DecodeChunk(int i,bool deathsOnly)
        {
            var c=index[i];
            reader.BaseStream.Position=c.Offset;
            return Decode(c,reader.ReadBytes(c.Size),deathsOnly);
        }
        Frame[] Decode(Entry c,byte[] data,bool deathsOnly)
        {
            var raw=Blocks.Decompress(data,c.Raw,packed);
            if(packed) raw=Blocks.Unpack(raw,c.Frames);
            var frames=new Frame[c.Frames];
            using(var r=new BinaryReader(new MemoryStream(raw)))
            {
                for(int k=0;k<frames.Length;k++)
                {
                    frames[k]=Codec.Decode(r,deathsOnly,compact);
                    if(k==0 ? frames[k].Time!=c.Start : frames[k].Time<=frames[k-1].Time) throw new InvalidDataException(Language.Pick("Неверное время кадра.", "Invalid frame time."));
                }
                if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Unexpected frame data");
            }
            return frames;
        }
        public static BodyTimeline ReadDeaths(string directory,CancellationToken cancel)
        {
            var result=new BodyTimeline();
            using var tape=new TapeReader(directory);
            for(int i=0;i<tape.index.Count;i++)
            {
                cancel.ThrowIfCancellationRequested();
                foreach(var frame in tape.DecodeChunk(i,true))
                    foreach(var pose in frame.Poses) result.Add(frame.Time,pose);
            }
            return result;
        }
        public void Seek(float time,out Frame a,out Frame b,out float alpha)
        {
            int lo=0, hi=index.Count;
            while(lo+1<hi) { int mid=(lo+hi)/2; if(index[mid].Start<=time) lo=mid; else hi=mid; }
            if(cached!=lo)
            {
                block=Get(lo);
                cached=lo;
            }
            ReadAhead(lo+1);
            int j=0;
            while(j+1<block.Length && block[j+1].Time<=time) j++;
            sampleIndex=j;
            a=block[j]; b=a;
            if(j+1<block.Length) b=block[j+1];
            else if(lo+1<index.Count) b=Get(lo+1)[0];
            alpha=b.Time>a.Time ? Math.Min(1,Math.Max(0,(time-a.Time)/(b.Time-a.Time))) : 0;
        }
        // Iterate in reverse from the frame selected by Seek. For a cut, stop
        // at the last idle before the action. Never cross an equipment change.
        // Bound the work on damaged tapes and items without an idle state.
        internal void MotionHistory(Pose actor,float since,bool cut,List<MotionSample> samples,bool hands)
        {
            samples.Clear();
            // Give the body controller a short run-up to blend into the
            // current stance and gait without choosing a clip for it.
            float start=cut ? block[sampleIndex].Time-(hands ? 15f:.35f) : since;
            for(int i=cached;i>=0;i--)
            {
                var frames=i==cached ? block : Get(i);
                for(int j=i==cached ? sampleIndex : frames.Length-1;j>=0;j--)
                {
                    var frame=frames[j];
                    if(frame.Time<=start)return;
                    Pose match=null;
                    foreach(var pose in frame.Poses)
                        if(pose.Actor==actor.Actor){match=pose;break;}
                    if(match?.Alive!=true || match.Motion is not {Commands:true} motion)return;
                    if(hands && (match.ModelId!=actor.ModelId || motion.Hands==null))return;
                    samples.Add(new MotionSample(frame.Time,motion));
                    if(cut && hands && motion.HandsIdle)return;
                }
                if(frames[0].Time<=start || samples.Count>=900)return;
            }
        }

        public void Dispose()
        {
            try { ahead?.Wait(); }
            catch(AggregateException) {}
            reader.Dispose();
        }
    }
}

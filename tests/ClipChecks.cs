using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        // frames.rr as 1.1.0 wrote it: one Deflate chunk of plain frames.
        static void OldFormat(Library lib)
        {
            var raid=new RaidInfo();
            string dir=lib.Folder(raid);
            Directory.CreateDirectory(dir);
            var plain=new MemoryStream();
            using(var block=new BinaryWriter(plain,System.Text.Encoding.UTF8,true))
                for(int i=0;i<10;i++) Codec.Encode(block,Generate(i,30,2));
            var packed=new MemoryStream();
            using(var z=new DeflateStream(packed,System.IO.Compression.CompressionLevel.Fastest,true)) plain.WriteTo(z);
            using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"frames.rr"))))
            {
                w.Write(Codec.Magic); w.Write(0f); w.Write(10); w.Write((int)plain.Length);
                w.Write((int)packed.Length); w.Write(packed.ToArray());
            }
            using(var reader=new TapeReader(dir))
            {
                reader.Seek(5/30f,out var frame,out _,out _);
                Same(Generate(5,30,2),frame);
            }
            lib.Delete(raid);
        }

        static void WriterFailure(Library lib)
        {
            var raid=new RaidInfo();
            string dir=lib.Folder(raid);
            var writer=new TapeWriter(dir);
            for(int i=0;i<90;i++) Enqueue(writer,Generate(i,30,2));
            var broken=Generate(90,30,2);
            broken.Poses[0].Actor=5000;
            Enqueue(writer,broken);
            writer.Dispose();
            Check(writer.Error!=null && writer.SavedTime>0,"Failure reported, not thrown");
            using(var reader=new TapeReader(dir))
            {
                reader.Seek(writer.SavedTime,out var end,out _,out _);
                Check(end.Time==writer.SavedTime,"Saved part still opens");
            }
            lib.Delete(raid);
        }

        static void Clips(Library lib)
        {
            OldFormat(lib);
            WriterFailure(lib);
            const int hz=30, seconds=40;
            var raid=new RaidInfo{Actors={new Actor{Name="a"},new Actor{Name="b"}},Hz=hz};
            foreach(float at in new[]{5f,30f})
            {
                raid.Kills.Add(new Kill{Name="b",Time=at});
                raid.Shots.Add(new Shot{Actor=0,Time=at,Points=new[]{Point(0,0,0),Point(1,1,1)}});
            }
            var flight=new Flight{Effect="test",Kind=Burst.Smoke,EmissionSeconds=60};
            flight.Add(new Flight.Sample(2,Point(1,1,1),Rotation(.1)),false);
            flight.Add(new Flight.Sample(3,Point(2,2,2),Rotation(.2)),true);
            raid.Grenades.Flights.Add(flight);
            var sound=new SoundTape();
            sound.Effects.Add(new Effect{Name="effect",Samples=44100,Frequency=44100});
            foreach(float at in new[]{1f,24f,35f})
                sound.Cues.Add(new Cue{Time=at,Duration=3,Volume=1,Pitch=1,Range=10});

            List<Chunk> last=null, held=null;
            using(var writer=new TapeWriter(16f))
            {
                for(int i=0;i<=seconds*hz;i++)
                {
                    // A hold at 10 s survives until the clip was taken, then the buffer shrinks again.
                    if(i==10*hz) writer.Hold(10);
                    if(i==35*hz) { writer.Take(10,c=>held=c); writer.Hold(float.MaxValue); }
                    Enqueue(writer,Generate(i,hz,2));
                }
                writer.Take(seconds-15,c=>last=c);
            }
            Check(held!=null && held[0].Start<=10 && held[held.Count-1].End>=34.9f,"Held recording kept");
            Check(last!=null && last[0].Start<=25 && last[0].Start>=23.5f && last[last.Count-1].End==seconds,"Last 15 seconds");

            float from=last[0].Start;
            var clip=new Clip(raid,seconds-15,seconds,"КЛИП"){Sound=sound};
            clip.Write(lib,last,0);
            var info=lib.All().Find(a=>a.Id==clip.Info.Id);
            Check(info!=null && info.Result=="КЛИП" && info.Duration==seconds-from,"Clip listed");
            Check(info.Kills.Count==1 && info.Kills[0].Time==30-from && raid.Kills[1].Time==30,"Kills moved, raid untouched");
            var shots=lib.Shots(info);
            Check(shots.Count==1 && shots[0].Time==30-from,"Shots moved");
            string dir=lib.Folder(info);
            var cues=SoundTape.Load(dir).Cues;
            Check(cues.Count==2 && cues[0].Time==0 && cues[0].Duration<3 && cues[1].Time==35-from,"Sounds cut and moved");
            var smoke=GrenadeTape.Load(dir).Flights;
            Check(smoke.Count==1 && smoke[0].Points.Count==1 && smoke[0].Start==0,"Smoke from before the clip");
            using(var reader=new TapeReader(dir))
            {
                reader.Seek(0,out var first,out _,out _);
                var original=Generate((int)Math.Round(from*hz),hz,2);
                original.Time=0;
                Same(original,first);
                reader.Seek(info.Duration,out var end,out _,out _);
                Check(end.Time==info.Duration,"Clip end");
            }
            Check(TapeReader.ReadDeaths(dir,CancellationToken.None).Bodies.Count==1,"Bodies in clip");
            using(var file=File.OpenWrite(Path.Combine(dir,"frames.rr")))
                file.Write(BitConverter.GetBytes(Codec.MotionMagic));
            using(var reader=new TapeReader(dir))
            {
                reader.Seek(info.Duration,out var end,out _,out _);
                Check(end.Time==info.Duration,"Early packed signature");
            }
            lib.Delete(info);
        }
    }
}

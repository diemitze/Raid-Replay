using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    // Store references to the locally installed game effects, never audio data.
    internal sealed class Effect
    {
        public string Name,Bundle;
        public int Samples,Frequency;
    }
    internal sealed class Cue
    {
        public int Effect;
        public float Time,Duration,Volume,Pitch,Range;
        public bool Loop;
        public Vector3 Position;
        internal Cue Copy() => (Cue)MemberwiseClone();
    }
    // A projectile can split and restart after penetrating a surface. Only the
    // first path near its shooter should produce a report. Coalesce pellets.
    internal static class ShotFilter
    {
        public static bool Accept(Shot shot,Vector3 shooter,ref float previous)
        {
            if(shot.Secondary || shot.Points==null || shot.Points.Length<2 || shot.Time-previous<.035f)return false;
            var p=shot.Points[0];
            float x=p.x-shooter.x,y=p.y-shooter.y,z=p.z-shooter.z;
            if(x*x+y*y+z*z>9f)return false;
            previous=shot.Time;
            return true;
        }
    }

    internal sealed class SoundTape
    {
        public readonly List<Effect> Effects=new List<Effect>();
        public readonly List<Cue> Cues=new List<Cue>();
        public const int Limit=300000;
        public void Save(string dir)
        {
            Cues.Sort((a,b)=>a.Time.CompareTo(b.Time));
            using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"effects.rr"))))
            {
                w.Write(Codec.Magic); w.Write(Effects.Count);
                foreach(var e in Effects)
                {
                    w.Write(e.Name); w.Write(e.Bundle??"");
                    w.Write(e.Samples);w.Write(e.Frequency);
                }
                w.Write(Cues.Count);
                foreach(var c in Cues)
                {
                    w.Write(c.Effect);w.Write(c.Time);w.Write(c.Duration);w.Write(c.Loop);
                    w.Write(c.Volume);w.Write(c.Pitch);w.Write(c.Range);Codec.Put(w,c.Position);
                }
            }
        }
        public static SoundTape Load(string dir)
        {
            var tape=new SoundTape();
            string path=Path.Combine(dir,"effects.rr");
            if(!File.Exists(path))return tape;
            if(new FileInfo(path).Length>32*1024*1024)throw new InvalidDataException(Language.Pick("Слишком большой список звуков.", "Sound list too large."));
            using(var r=new BinaryReader(File.OpenRead(path)))
            {
                if(r.ReadInt32()!=Codec.Magic)throw new InvalidDataException();
                int n=Codec.Count(r.ReadInt32(),32000);
                for(int i=0;i<n;i++)
                {
                    var e=new Effect{Name=r.ReadString(),Bundle=r.ReadString(),Samples=r.ReadInt32(),Frequency=r.ReadInt32()};
                    if(e.Name.Length>256 || e.Bundle.Length>512 || e.Samples<=0 || e.Frequency<=0)throw new InvalidDataException();
                    tape.Effects.Add(e);
                }
                int count=Codec.Count(r.ReadInt32(),Limit);
                float last=0;
                for(int i=0;i<count;i++)
                {
                    var c=new Cue{Effect=Codec.Count(r.ReadInt32(),n-1),Time=r.ReadSingle(),Duration=r.ReadSingle(),Loop=r.ReadBoolean(),
                        Volume=r.ReadSingle(),Pitch=r.ReadSingle(),Range=r.ReadSingle(),Position=Codec.Get(r)};
                    if(!(c.Time>=last && c.Time<=86500 && c.Duration>=0 && c.Duration<=120 &&
                         c.Volume>=0 && c.Volume<=1 && c.Pitch>=.05f && c.Pitch<=3 && c.Range>=1 && c.Range<=5000))
                        throw new InvalidDataException(Language.Pick("Некорректное звуковое событие.", "Invalid sound event."));
                    last=c.Time;
                    tape.Cues.Add(c);
                }
            }
            return tape;
        }
    }
}

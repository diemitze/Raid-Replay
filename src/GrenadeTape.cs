using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RaidReplay
{
    internal enum Burst : byte { Frag, Flash, Smoke, Other }

    internal sealed class Flight
    {
        public readonly record struct Sample(float Time, Vector3 Position, Quaternion Rotation);
        public readonly List<Sample> Points = new();
        public string Bundle="", Effect="";
        public Burst Kind;
        public bool Detonated;
        public float EmissionSeconds;
        public float EffectLife=>Kind==Burst.Smoke ? Math.Max(5,EmissionSeconds) : 5;
        public float Start => Points[0].Time;
        public float End => Points[^1].Time;

        // The airborne object and the in-hand prefab share a bundle. Match
        // the throw once, at release, so rewinding also restores the mesh.
        internal int ReleasedModel(Frame frame,Dictionary<int,string> props)
        {
            int model=-1;
            var origin=Points[0].Position;
            float nearest=2.5f*2.5f;
            foreach(var pose in frame.Poses)
            {
                if(!pose.Alive || !props.TryGetValue(pose.ModelId,out string path) || path!=Bundle)continue;
                var p=pose.Anchor(FilmRig.Prop,out var hand) ? hand.Position : pose.Eye;
                float x=p.x-origin.x,y=p.y-origin.y,z=p.z-origin.z;
                float distance=x*x+y*y+z*z;
                if(distance>=nearest)continue;
                nearest=distance;
                model=pose.ModelId;
            }
            return model;
        }

        // Both the registration callback and the sampler can see the same frame.
        public void Add(Sample p, bool burst)
        {
            if(Detonated || (Points.Count>0 && p.Time<End))return;
            if(Points.Count>0 && p.Time==End)Points[^1]=p;
            else Points.Add(p);
            Detonated=burst;
        }

        public bool At(float time,out Sample a,out Sample b,out float blend)
        {
            a=b=default; blend=0;
            if(Points.Count==0 || time<Start || time>=End)return false;
            int lo=0,hi=Points.Count-1;
            while(hi-lo>1)
            {
                int i=(lo+hi)/2;
                if(Points[i].Time<=time)lo=i;else hi=i;
            }
            a=Points[lo]; b=Points[hi];
            blend=(time-a.Time)/(b.Time-a.Time);
            return true;
        }
    }

    internal sealed class GrenadeTape
    {
        const int Signature=0x31475252;
        public const int MaxFlights=2048, MaxSamples=500000;
        public readonly List<Flight> Flights=new();

        internal static bool Allowed(string key)
        {
            if(string.IsNullOrEmpty(key) || key.Length>256 || key.Contains("..") ||
                !key.EndsWith(".bundle",StringComparison.Ordinal) ||
                !(key.StartsWith("assets/content/weapons/",StringComparison.Ordinal) ||
                  key.StartsWith("assets/content/items/",StringComparison.Ordinal)))return false;
            foreach(char c in key)
                if(!char.IsAsciiLetterOrDigit(c) && c is not ('/' or '_' or '-' or '.' or ' '))return false;
            return true;
        }
        public void Save(string directory)
        {
            if(Flights.Count==0)return;
            using var w=new BinaryWriter(File.Create(Path.Combine(directory,"grenades.rr")));
            w.Write(Signature); w.Write(Codec.Count(Flights.Count,MaxFlights));
            int left=MaxSamples;
            foreach(var flight in Flights)
            {
                w.Write(flight.Bundle); w.Write(flight.Effect); w.Write((byte)flight.Kind);
                w.Write(flight.Detonated);w.Write(flight.EmissionSeconds);
                w.Write(Codec.Count(flight.Points.Count,left)); left-=flight.Points.Count;
                foreach(var p in flight.Points)
                {
                    w.Write(p.Time); Codec.Put(w,p.Position);
                    var q=p.Rotation;
                    w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w);
                }
            }
        }
        public static GrenadeTape Load(string directory)
        {
            var tape=new GrenadeTape();
            string path=Path.Combine(directory,"grenades.rr");
            if(!File.Exists(path))return tape;
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.BaseStream.Length>18*1024*1024 || r.ReadInt32()!=Signature)throw new InvalidDataException();
            int total=Codec.Count(r.ReadInt32(),MaxFlights),left=MaxSamples;
            for(int i=0;i<total;i++)
            {
                var flight=new Flight{Bundle=r.ReadString(),Effect=r.ReadString(),Kind=(Burst)r.ReadByte(),Detonated=r.ReadBoolean()};
                flight.EmissionSeconds=r.ReadSingle();
                if((flight.Bundle!="" && !Allowed(flight.Bundle)) || flight.Effect.Length>128 || flight.Kind>Burst.Other ||
                   !(flight.EmissionSeconds>=0 && flight.EmissionSeconds<=120))
                    throw new InvalidDataException();
                int count=Codec.Count(r.ReadInt32(),left);
                if(count==0)throw new InvalidDataException();
                left-=count;
                float last=-1;
                for(int j=0;j<count;j++)
                {
                    float time=r.ReadSingle();
                    var pos=Codec.Get(r);
                    var q=new Quaternion{x=r.ReadSingle(),y=r.ReadSingle(),z=r.ReadSingle(),w=r.ReadSingle()};
                    float norm=q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w;
                    if(!(time>=0 && time>last && time<=86500 && norm>.98f && norm<1.02f))throw new InvalidDataException();
                    flight.Points.Add(new Flight.Sample(time,pos,q)); last=time;
                }
                tape.Flights.Add(flight);
            }
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException();
            return tape;
        }
    }
}

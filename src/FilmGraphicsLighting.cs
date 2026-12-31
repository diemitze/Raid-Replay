using System;
using System.Collections.Generic;
using System.IO;
using EFT.Weather;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    // Recorded environment is separate from the viewer's current quality settings.
    // Only numeric values survive a raid. No scene objects or camera components
    // are serialized, and older recordings need no migration.
    internal sealed class FilmLighting
    {
        const int Limit = 18000;
        const int Magic = 0x314C5252; // RRL1
        const string FileName = "lighting.rr";
        readonly List<LightSample> samples = new();
        public int Count => samples.Count;
        float next;
        WeatherControllerRs weather;
        bool skyUnavailable;

        internal struct LightSample
        {
            public float Time, Ambient, Density, Start, End, Strength, Shadow;
            public Color Sky, Horizon, Ground, Fog, Sun;
            public AmbientMode Mode;
            public FogMode Mist;
            public Quaternion Rotation;
            public LightShadows Shadows;
            public bool FogOn, SunOn;

            public static LightSample Current() => new()
            {
                Mode = RenderSettings.ambientMode,
                Ambient = RenderSettings.ambientIntensity,
                Sky = RenderSettings.ambientSkyColor,
                Horizon = RenderSettings.ambientEquatorColor,
                Ground = RenderSettings.ambientGroundColor,
                FogOn = RenderSettings.fog,
                Fog = RenderSettings.fogColor,
                Mist = RenderSettings.fogMode,
                Density = RenderSettings.fogDensity,
                Start = RenderSettings.fogStartDistance,
                End = RenderSettings.fogEndDistance
            };

            public void Apply()
            {
                RenderSettings.ambientSkyColor = Sky;
                RenderSettings.ambientEquatorColor = Horizon;
                RenderSettings.ambientGroundColor = Ground;
                RenderSettings.ambientIntensity = Ambient;
                RenderSettings.ambientMode = Mode;
                RenderSettings.fogColor = Fog;
                RenderSettings.fogMode = Mist;
                RenderSettings.fogDensity = Density;
                RenderSettings.fogStartDistance = Start;
                RenderSettings.fogEndDistance = End;
                RenderSettings.fog = FogOn;
            }
        }

        // EFT's sky is driven by RenderStack. Its diffuse light can be very
        // different from the three placeholder colours in RenderSettings.
        // Project it into the existing on-disk fields without changing RRL1.
        void CaptureSky(ref LightSample sample)
        {
            if (skyUnavailable || !weather || weather._sky == null) return;
            try
            {
                var sh = weather._sky.HarmonicsContainer.FullSH;
                Il2CppStructArray<Vector3> directions = new Vector3[]
                    { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
                var colors = new Il2CppStructArray<Color>(6);
                sh.Evaluate(directions,colors);
                Color sky = colors[0], ground = colors[1], horizon = (colors[2]+colors[3]+colors[4]+colors[5])*.25f;
                bool Valid(Color c) => c.r is >= 0 and <= 16 && c.g is >= 0 and <= 16 && c.b is >= 0 and <= 16;
                if (!Valid(sky) || !Valid(ground) || !Valid(horizon) ||
                    Math.Max(sky.maxColorComponent,horizon.maxColorComponent) < .001f) return;
                sample.Sky = sky;
                sample.Horizon = horizon;
                sample.Ground = ground;
                sample.Mode = AmbientMode.Trilight;
                sample.Ambient = 1;
            }
            catch (Exception e)
            {
                skyUnavailable = true;
                Plugin.Log.LogWarning("Для записи фонового света используются параметры Unity",e);
            }
        }

        public void Sample(float time)
        {
            if (time < next || Count >= Limit) return;
            next = time + 5;
            try
            {
                var sample = LightSample.Current();
                sample.Time = time;
                sample.Rotation = Quaternion.identity;
                // RenderSettings.sun is stripped in some EFT players. Query the
                // raid sky directly, never pick an arbitrary menu or portrait lamp.
                if (Count == 0) weather = Object.FindObjectOfType<WeatherControllerRs>();
                CaptureSky(ref sample);
                var sun = weather ? weather._sky?.Sun : null;
                if (sun && sun.isActiveAndEnabled && sun.type == LightType.Directional)
                {
                    sample.SunOn = true;
                    sample.Rotation = sun.transform.rotation;
                    sample.Sun = sun.color;
                    sample.Strength = sun.intensity;
                    sample.Shadow = sun.shadowStrength;
                    sample.Shadows = sun.shadows;
                }
                samples.Add(sample);
            }
            catch (Exception e)
            {
                next = float.PositiveInfinity;
                Plugin.Log.LogWarning("Замер освещения рейда отключён", e);
            }
        }

        public void Save(string directory)
        {
            if (Count == 0) return;
            using var w = new BinaryWriter(File.Open(Path.Combine(directory,FileName), FileMode.CreateNew, FileAccess.Write));
            void Rgb(Color c) { w.Write(c.r); w.Write(c.g); w.Write(c.b); }
            w.Write(Magic);
            w.Write(Count);
            foreach (var s in samples)
            {
                w.Write(s.Time);
                w.Write((byte)s.Mode); w.Write(s.Ambient);
                Rgb(s.Sky); Rgb(s.Horizon); Rgb(s.Ground);
                w.Write(s.FogOn); w.Write((byte)s.Mist); Rgb(s.Fog);
                w.Write(s.Density); w.Write(s.Start); w.Write(s.End);
                w.Write(s.SunOn); Rgb(s.Sun);
                w.Write(s.Strength); w.Write(s.Shadow); w.Write((byte)s.Shadows);
                w.Write(s.Rotation.x); w.Write(s.Rotation.y); w.Write(s.Rotation.z); w.Write(s.Rotation.w);
            }
        }

        // Copy on the game thread; the returned writer moves the range so the clip starts at zero.
        public Action<string,float,float> Snapshot()
        {
            var taken=samples.ToArray();
            return (directory,from,to)=>
            {
                var clip=new FilmLighting();
                int first=0;
                while(first+1<taken.Length && taken[first+1].Time<=from) first++;
                for(int i=first;i<taken.Length && taken[i].Time<=to;i++)
                {
                    var s=taken[i];
                    s.Time=Math.Max(0,s.Time-from);
                    clip.samples.Add(s);
                }
                clip.Save(directory);
            };
        }

        public static FilmLighting Load(string directory)
        {
            var file = new FileInfo(Path.Combine(directory,FileName));
            if (!file.Exists) return null;
            if (file.Length > 2*1024*1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException();
            using var r = new BinaryReader(file.OpenRead());
            if (r.ReadInt32() != Magic) throw new InvalidDataException();
            int count = Codec.Count(r.ReadInt32(),Limit);
            float Number(float min, float max)
            {
                float v = r.ReadSingle();
                if (!(v >= min && v <= max)) throw new InvalidDataException();
                return v;
            }
            Color Rgb() => new() { r=Number(-64,128), g=Number(-64,128), b=Number(-64,128), a=1 };
            var result = new FilmLighting();
            float previous = -1;
            for (int i=0; i<count; i++)
            {
                var s = new LightSample
                {
                    Time = Number(0,86400),
                    Mode = (AmbientMode)r.ReadByte(), Ambient = Number(0,128),
                    Sky = Rgb(), Horizon = Rgb(), Ground = Rgb(),
                    FogOn = r.ReadBoolean(), Mist = (FogMode)r.ReadByte(), Fog = Rgb(),
                    Density = Number(0,128), Start = Codec.Number(r), End = Codec.Number(r),
                    SunOn = r.ReadBoolean(), Sun = Rgb(),
                    Strength = Number(0,100000), Shadow = Number(0,1), Shadows = (LightShadows)r.ReadByte(),
                    Rotation = new Quaternion { x=Number(-1,1), y=Number(-1,1), z=Number(-1,1), w=Number(-1,1) }
                };
                var q = s.Rotation;
                if (s.Time <= previous || !Enum.IsDefined(s.Mode) || !Enum.IsDefined(s.Mist) ||
                    !Enum.IsDefined(s.Shadows) || Math.Abs(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w-1) > .01f)
                    throw new InvalidDataException();
                result.samples.Add(s);
                previous = s.Time;
            }
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException();
            return count > 0 ? result : null;
        }

        public LightSample At(float time)
        {
            int lo=0, hi=Count;
            while (lo+1 < hi)
            {
                int mid=(lo+hi)/2;
                if (samples[mid].Time <= time) lo=mid;
                else hi=mid;
            }
            var a=samples[lo];
            if (hi == Count || time <= a.Time) return a;
            var b=samples[hi];
            float t=(time-a.Time)/(b.Time-a.Time);
            a.Sky = Color.Lerp(a.Sky,b.Sky,t);
            a.Horizon = Color.Lerp(a.Horizon,b.Horizon,t);
            a.Ground = Color.Lerp(a.Ground,b.Ground,t);
            a.Ambient = Mathf.Lerp(a.Ambient,b.Ambient,t);
            if (a.FogOn && b.FogOn && a.Mist == b.Mist)
            {
                a.Fog = Color.Lerp(a.Fog,b.Fog,t);
                a.Density = Mathf.Lerp(a.Density,b.Density,t);
                a.Start = Mathf.Lerp(a.Start,b.Start,t);
                a.End = Mathf.Lerp(a.End,b.End,t);
            }
            if (a.SunOn && b.SunOn)
            {
                a.Sun = Color.Lerp(a.Sun,b.Sun,t);
                a.Strength = Mathf.Lerp(a.Strength,b.Strength,t);
                a.Shadow = Mathf.Lerp(a.Shadow,b.Shadow,t);
                a.Rotation = Quaternion.Slerp(a.Rotation,b.Rotation,t);
            }
            return a;
        }
    }
}

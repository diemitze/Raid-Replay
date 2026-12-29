using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    // Fog is measured from the camera. The map is culled around the victim
    // with room for the full orbit, so zooming never reloads the scene.
    internal readonly struct HitFog
    {
        internal const float MaxZoomDistance = 8;
        const float Clearance = 2;
        const float Fade = 13;
        readonly float? separation;
        HitFog(float distance) => separation = distance;

        internal static HitFog Between(Vector3 victim, Vector3? shooter)
        {
            if (shooter is not Vector3 p) return default;
            float x=p.x-victim.x, y=p.y-victim.y, z=p.z-victim.z;
            float distance=MathF.Sqrt(x*x+y*y+z*z);
            return float.IsFinite(distance) ? new HitFog(distance) : default;
        }

        internal (float start,float end) At(float cameraDistance)
        {
            float start=separation is float d ? Math.Max(4,d+cameraDistance+Clearance) : 4;
            return (start,start+Fade);
        }

        internal float Range => (separation ?? 0) + MaxZoomDistance + Clearance + Fade + 5;
    }

    // Conservative horizontal footprints of EFT 48982 scenes, grouped into 8 m runs.
    internal static class HitCells
    {
        internal const float NearClip = .035f;
        static readonly Dictionary<int, short[]> cells = Read();

        static Dictionary<int, short[]> Read()
        {
            var result = new Dictionary<int, short[]>();
            using var stream = typeof(HitCells).Assembly.GetManifestResourceStream("RaidReplay.HitCells.bin");
            using var r = new BinaryReader(stream);
            while (stream.Position < stream.Length)
            {
                int scene = r.ReadUInt16();
                var runs = new short[3 * Codec.Count(r.ReadInt32(), 100000)];
                for (int i = 0; i < runs.Length; i++) runs[i] = r.ReadInt16();
                result.Add(scene, runs);
            }
            return result;
        }

        public static bool Near(int scene, Vector3 center, float range)
        {
            if (!cells.TryGetValue(scene, out var runs)) return true;
            for (int i = 0; i < runs.Length; i += 3)
            {
                float z = 8 * runs[i], min = 8 * runs[i+1], max = 8 * (runs[i+2]+1);
                float dz = Math.Max(0, Math.Max(z-center.z, center.z-z-8));
                float dx = Math.Max(0, Math.Max(min-center.x, center.x-max));
                if (dx*dx + dz*dz <= range*range) return true;
            }
            return false;
        }
    }
}

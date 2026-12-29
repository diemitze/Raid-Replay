using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    // One depth-tested mesh. The tube and arrows are fixed in the map as the camera moves.
    internal sealed class HitPath : IDisposable
    {
        readonly GameObject root;
        readonly Mesh mesh;
        const int Sides = 12;

        public HitPath(WorldGraphics world)
        {
            root = world.Child("RaidReplay • Траектория");
            mesh = new Mesh { name = "RaidReplay.HitPath" };
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = world.Amber;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        public void Set(Vector3? point, Vector3? direction, Pose shooter, float range)
        {
            root.SetActive(false);
            if (!point.HasValue || !direction.HasValue) return;
            Vector3 end = point.Value, axis = direction.Value;
            float length = 4;
            if (shooter != null)
            {
                var origin = shooter.Joints?.Length > 17 ? shooter.Joints[17] : shooter.Eye;
                length = Mathf.Min(range, Vector3.Distance(origin, end));
            }
            if (length < .025f) return;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            void Section(float start, float stop, float a, float b)
            {
                int first = vertices.Count;
                for (int i = 0; i < Sides; i++)
                {
                    float angle = 2*Mathf.PI*i/Sides;
                    var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                    vertices.Add(radial*a + Vector3.forward*start);
                    vertices.Add(radial*b + Vector3.forward*stop);
                    int k = first+2*i, next = first+2*((i+1)%Sides);
                    indices.Add(k); indices.Add(next); indices.Add(k+1);
                    indices.Add(next); indices.Add(next+1); indices.Add(k+1);
                }
            }
            Section(-length, 0, .005f, .005f);
            // Keep even long paths below the mesh's 16-bit vertex limit.
            float spacing = Mathf.Max(.48f, length/256);
            for (float d=.14f; d+.085f<length; d+=spacing)
            {
                Section(-d-.085f, -d, .024f, .005f);
                Section(-d-.085f, -d-.085f, .005f, .024f);
            }
            root.transform.SetPositionAndRotation(end, Quaternion.LookRotation(axis,
                Mathf.Abs(axis.y)>.99f ? Vector3.right : Vector3.up));
            mesh.Clear();
            mesh.vertices = vertices.ToArray();
            mesh.triangles = indices.ToArray();
            mesh.RecalculateBounds();
            root.SetActive(true);
        }

        public void Dispose()
        {
            if (root) Object.Destroy(root);
            if (mesh) Object.Destroy(mesh);
        }
    }
}

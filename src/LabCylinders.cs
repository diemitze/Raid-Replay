using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed class LabCylinders
    {
        sealed class Cylinder
        {
            internal Vector3 Center;
            internal readonly List<Renderer> Parts=new();
            internal float Time;
            internal bool Hidden;
        }

        readonly Dictionary<Transform,Cylinder> models=new();
        readonly List<Cylinder> exploded=new();
        internal int Count => models.Count;

        internal static bool IsCylinder(string name) =>
            name.StartsWith("INTERACTIVE_Gas_Cylinder_",StringComparison.Ordinal) ||
            name.StartsWith("INTERACTIVE_Fire_Extinguisher_",StringComparison.Ordinal);

        // Only the original active meshes (body, selected decal and shadow).
        // Keep their materials and the main replay layer in both viewing modes.
        internal bool Add(Renderer renderer)
        {
            if(!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.TryCast<MeshRenderer>()==null)return false;
            var parent=renderer.transform.parent;
            if(!parent || !IsCylinder(parent.name))return false;
            if(!models.TryGetValue(parent,out var model))
                models.Add(parent,model=new Cylinder{Center=parent.position});
            model.Parts.Add(renderer);
            return true;
        }

        // Even old tapes contain the fragment origin at the prop's pivot. Do not
        // use the end of an incoming shot, which may hit without an explosion.
        internal static float BurstTime(Vector3 center,List<Shot> shots)
        {
            foreach(var shot in shots)
            {
                var point=shot.Points[0];
                float x=point.x-center.x,y=point.y-center.y,z=point.z-center.z;
                if(x*x+y*y+z*z<=.002f*.002f)return shot.Time;
            }
            return float.PositiveInfinity;
        }

        internal int Match(List<Shot> shots)
        {
            exploded.Clear();
            foreach(var model in models.Values)
            {
                model.Time=BurstTime(model.Center,shots);
                if(float.IsFinite(model.Time))exploded.Add(model);
            }
            return exploded.Count;
        }

        internal void Apply(float time)
        {
            foreach(var model in exploded)
            {
                bool hidden=time>=model.Time;
                if(hidden==model.Hidden)continue;
                foreach(var part in model.Parts)if(part)part.enabled=!hidden;
                model.Hidden=hidden;
            }
        }

        internal void Clear()
        {
            models.Clear();
            exploded.Clear();
        }
    }
}

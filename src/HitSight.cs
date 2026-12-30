using System;
using System.Collections.Generic;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace RaidReplay
{
    // Only the isolated map's solid surfaces. No global scene queries, collision
    // callbacks, triggers, character colliders or physics simulation.
    internal sealed class HitSight
    {
        readonly int solid=LayerMask.NameToLayer("HighPolyCollider");
        readonly int door=LayerMask.NameToLayer("DoorLowPolyCollider");
        readonly int terrain=LayerMask.NameToLayer("Terrain");
        readonly int interactive=LayerMask.NameToLayer("Interactive");
        readonly List<(Collider shape, HitFraming.Box box, bool movable)> all=new();
        readonly List<(Collider shape, HitFraming.Box box, bool active)> local=new();
        readonly List<Collider> enabled=new();
        internal int Count => local.Count;
        internal int Rays { get; private set; }

        internal void Remember(Collider shape)
        {
            var obj=shape.gameObject;
            int layer=obj.layer;
            if (layer!=solid && layer!=door && layer!=terrain && layer!=interactive && layer!=0) return;
            if (shape.isTrigger || !obj.activeInHierarchy) return;
            var bounds=shape.bounds;
            if (bounds.size.sqrMagnitude<.015f) return;
            all.Add((shape,new HitFraming.Box(bounds.min,bounds.max),layer==door || layer==interactive));
        }

        internal void Begin(Vector3 center)
        {
            Rays=0;
            local.Clear();
            var origin=new V(center.x,center.y,center.z);
            foreach (var item in all)
            {
                // Initial camera distance is at most 8 m. Include pivot offsets
                // and leave room for doors to move from their loaded positions.
                if (!item.box.Near(origin,12)) continue;
                var box=item.box;
                if (item.movable)
                {
                    if (!item.shape) continue;
                    // Recorded doors may have rotated since the scene was loaded.
                    enabled.Add(item.shape);
                    item.shape.enabled=true;
                    var bounds=item.shape.bounds;
                    box=new HitFraming.Box(bounds.min,bounds.max);
                }
                local.Add((item.shape,box,item.movable));
            }
        }

        internal bool Blocked(V target,V eye)
        {
            var delta=eye-target;
            float length=delta.Length();
            if (length<.05f) return false;
            V dir=delta/length;
            var start=target+dir*.035f;
            var end=eye+dir*.14f;
            var inverse=HitFraming.Inverse(end-start);
            var ray=new Ray(new Vector3(start.X,start.Y,start.Z),new Vector3(dir.X,dir.Y,dir.Z));
            var back=new Ray(new Vector3(end.X,end.Y,end.Z),new Vector3(-dir.X,-dir.Y,-dir.Z));
            for (int i=0;i<local.Count;i++)
            {
                var (shape,box,active)=local[i];
                if (!box.Intersects(start,inverse)) continue;
                // Enable only shapes intersecting a trial ray, synchronously,
                // until the camera is chosen. No frame or physics step in between.
                if (!active)
                {
                    if (!shape) continue;
                    enabled.Add(shape);
                    shape.enabled=true;
                    var bounds=shape.bounds;
                    local[i]=(shape,new HitFraming.Box(bounds.min,bounds.max),true);
                }
                Rays++;
                // A wall may have triangles facing only one way.
                if (shape.Raycast(ray,out RaycastHit _,length+.105f) ||
                    shape.Raycast(back,out RaycastHit _,length+.105f)) return true;
            }
            return false;
        }

        internal void End()
        {
            foreach (var shape in enabled) if (shape) shape.enabled=false;
            enabled.Clear();
            local.Clear();
        }
        internal void Clear() { End(); all.Clear(); }
    }
}

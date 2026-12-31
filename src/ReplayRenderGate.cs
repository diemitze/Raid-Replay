using System;
using UnityEngine;

namespace RaidReplay
{
    // LateUpdate submits the pose. Unity updates the skinned meshes later,
    // before the first automatic camera cull. A manual Camera.Render here
    // re-enters onPreCull, so consume the request before calling the viewer.
    internal sealed class ReplayRenderGate : IDisposable
    {
        readonly Action draw;
        readonly Camera.CameraCallback callback;
        int pending=-1;
        internal ReplayRenderGate(Action draw)
        {
            this.draw=draw;
#if UNITY_EDITOR
            callback=BeforeCamera;
#else
            callback=(Action<Camera>)BeforeCamera;
#endif
            Camera.onPreCull+=callback;
        }

        internal void Queue()=>pending=Time.frameCount;
        void BeforeCamera(Camera camera)
        {
            if(pending>=0 && camera && camera.isActiveAndEnabled)Flush();
        }

        internal void Flush()
        {
            if(pending<0)return;
            int frame=pending;
            pending=-1;
            if(frame==Time.frameCount)draw();
        }

        public void Dispose()
        {
            pending=-1;
            Camera.onPreCull-=callback;
        }
    }
}

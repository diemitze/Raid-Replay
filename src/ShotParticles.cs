using System;
using UnityEngine;
using Object=UnityEngine.Object;
using Slot=Il2CppSystems.Effects.Effects.Effect.ParticleSys;

namespace RaidReplay
{
    // Bind the game's own slot to a private copy of its emitter. EFT decides
    // the counts, angular distribution, speed, size, colour and camera LOD.
    internal sealed class ShotParticles
    {
        readonly Slot slot;
        readonly ShotEmitter output;
        internal ShotParticles(Slot original,ShotEmitter output)
        {
            this.output=output;
            slot=new Slot{
                Particle=output.Native,Distance=original.Distance,RandomType=original.RandomType,
                MinCount=original.MinCount,RandomCountRange=original.RandomCountRange,
                UseRandomScale=original.UseRandomScale,RandomScale=original.RandomScale
            };
        }
        internal void Emit(Vector3 position,Vector3 normal,float distance,float time)
        {
            output.Prepare(time);
            slot.Emit(position,normal,distance);
        }
    }

    internal sealed class ShotEmitter : IDisposable
    {
        readonly GameObject root;
        readonly ParticleSystem particles;
        readonly SimpleSparksAdapter sparks;
        readonly SimpleSparksRenderer lines;
        readonly float shift;
        public readonly Emitter Native;
        float timestamp=float.NaN,origin;
        internal ShotEmitter(WorldGraphics world,Emitter source)
        {
            root=world.Child("EFT • "+source.name);
            root.SetActive(false);
            try
            {
                Native=Object.Instantiate(source,root.transform,false);
                var obj=Native.gameObject;
                obj.transform.localPosition=Vector3.zero;
                foreach(var t in obj.GetComponentsInChildren<Transform>(true))t.gameObject.layer=world.Layer;
                foreach(var script in obj.GetComponentsInChildren<MonoBehaviour>(true))
                    if(script)script.enabled=false;
                Native.enabled=true;
                if(Native.TryCast<ParticleSystemAdapter>() is { } adapter)
                {
                    particles=obj.GetComponent<ParticleSystem>();
                    if(!particles)throw new InvalidOperationException("ParticleSystem");
                    adapter.ParticleSystemObject=particles;
                    foreach(var ps in obj.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main=ps.main;
                        main.playOnAwake=false;
                        main.stopAction=ParticleSystemStopAction.None;
                    }
                }
                else if(Native.TryCast<SimpleSparksAdapter>() is { } adapterSparks)
                {
                    sparks=adapterSparks;
                    lines=obj.GetComponent<SimpleSparksRenderer>();
                    if(!lines)throw new InvalidOperationException("SimpleSparksRenderer");
                    sparks.SimpleSparksObject=lines;
                    shift=sparks.EmissionTimeShift;
                }
                else throw new InvalidOperationException("EFT emitter • "+source.name);
                obj.SetActive(true);
                root.SetActive(true);
                Reset();
            }
            catch { Dispose();throw; }
        }

        internal void Reset()
        {
            bool used=!float.IsNaN(timestamp);
            timestamp=float.NaN;
            if(particles)particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            if(lines)
            {
                // Changing the shader clock on a backward seek must not revive
                // the previous timeline's spark segments.
                lines._renderer.enabled=false;
                if(used)
                {
                    lines._lastPos=0;
                    lines.Awake();
                    lines.enabled=false;
                }
            }
        }

        internal void Prepare(float time)
        {
            if(float.IsNaN(timestamp))
            {
                timestamp=time;
                origin=Time.time-time;
                if(particles)particles.Simulate(0,true,true,false);
            }
            else Advance(time);
            if(sparks)sparks.EmissionTimeShift=shift+(time+origin-Time.time);
        }

        internal void Advance(float time)
        {
            if(float.IsNaN(timestamp))return;
            if(particles && time>timestamp)particles.Simulate(time-timestamp,true,false,false);
            if(lines)
            {
                lines.LateUpdate();
                var block=lines._materialPropertyBlock;
                block.SetFloat(SimpleSparksRenderer._mainTime,time+origin);
                block.SetFloat(SimpleSparksRenderer._lastMainTime,timestamp+origin);
                lines._renderer.SetPropertyBlock(block);
                lines._renderer.enabled=true;
            }
            timestamp=time;
        }

        public void Dispose()
        {
            if(root){root.SetActive(false);Object.Destroy(root);}
        }
    }
}

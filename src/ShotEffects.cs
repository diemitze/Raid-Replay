using System;
using System.Collections.Generic;
using UnityEngine;
using EFT.Ballistics;
using EffectSet=Il2CppSystems.Effects.Effects;

namespace RaidReplay
{
    internal sealed partial class ReplayObjects
    {
        readonly bool hasShots;
        readonly List<Shot> impacts;
        readonly Dictionary<MaterialType,EffectSet.Effect> surfaces=new();
        readonly Dictionary<MaterialType,List<ShotParticles>> recipes=new();
        readonly Dictionary<int,ShotEmitter> emitters=new();
        float effectsTime=float.NaN;

        void ReadShotEffects(EffectSet source)
        {
            // Same first match as Effects.InitDictionaryAndNames. Do not activate
            // the global Effects prefab or its raid, audio and decal systems.
            foreach(var effect in source.EffectsArray)
            {
                if(effect?.MaterialTypes==null)continue;
                foreach(var id in effect.MaterialTypes)surfaces.TryAdd(id,effect);
            }
        }

        static MaterialType MaterialOf(Shot s)
        {
            if(s.MaterialId>=0)return (MaterialType)s.MaterialId;
            // 2.4.0 kept broad categories. Earlier polylines can only use
            // the game's own default (None / DefaultNoDecal).
            return s.Surface switch {
                ImpactKind.Metal=>MaterialType.MetalThick,
                ImpactKind.Body=>MaterialType.Body,
                ImpactKind.Glass=>MaterialType.Glass,
                ImpactKind.Concrete=>MaterialType.Concrete,
                ImpactKind.Wood=>MaterialType.WoodThick,
                ImpactKind.Water=>MaterialType.Water,
                _=>MaterialType.None
            };
        }

        List<ShotParticles> Bind(MaterialType id,EffectSet.Effect effect)
        {
            var set=new List<ShotParticles>();
            recipes.Add(id,set);
            if(effect.Particles!=null)foreach(var slot in effect.Particles)
            {
                if(slot==null || !slot.Particle)continue;
                var source=slot.Particle;
                int key=source.GetInstanceID();
                try
                {
                    if(!emitters.TryGetValue(key,out var emitter))
                    {
                        emitter=new ShotEmitter(world,source);
                        emitters.Add(key,emitter);
                    }
                    set.Add(new ShotParticles(slot,emitter));
                }
                catch(Exception e){Warn("EFT emitter "+source.name,e);}
            }
            return set;
        }

        void Impact(Shot shot,float time)
        {
            var id=MaterialOf(shot);
            if(!surfaces.TryGetValue(id,out var effect) && !surfaces.TryGetValue(id=MaterialType.None,out effect))return;
            var n=shot.Normal;
            if(n.sqrMagnitude<.01f)n=shot.Points[^2]-shot.Points[^1];
            if(n.sqrMagnitude<.000001f)n=shot.Points[0]-shot.Points[^1];
            if(n.sqrMagnitude<.000001f)return;
            n=n.normalized;
            var point=shot.Impact+n*effect.ParticlesShift;
            float distance=Vector3.Distance(world.Camera.transform.position,shot.Impact);
            if(!recipes.TryGetValue(id,out var recipe))recipe=Bind(id,effect);
            foreach(var slot in recipe)slot.Emit(point,n,distance,time);
        }

        internal void DrawImpacts(float time,bool show)
        {
            if(surfaces.Count==0 || (show && time==effectsTime))return;
            try
            {
                bool seek=!float.IsFinite(effectsTime) || time<effectsTime || time-effectsTime>.5f;
                if(!show || seek)
                {
                    if(!float.IsNaN(effectsTime))foreach(var emitter in emitters.Values)emitter.Reset();
                    effectsTime=float.NaN;
                    if(!show)return;
                }
                int end=BallisticEvents.After(impacts,time,true);
                int begin=BallisticEvents.After(impacts,seek ? time-3f:effectsTime,true);
                // Rebuild only a short visible tail on a cut. No gameplay hit or sound.
                for(int i=Math.Max(begin,end-128);i<end;i++)Impact(impacts[i],impacts[i].ImpactTime);
                foreach(var emitter in emitters.Values)emitter.Advance(time);
                effectsTime=time;
            }
            catch(Exception e)
            {
                Warn("воспроизведение попаданий EFT",e);
                surfaces.Clear();
                DisposeImpacts();
            }
        }

        void DisposeImpacts()
        {
            foreach(var emitter in emitters.Values)emitter.Dispose();
            emitters.Clear();
            recipes.Clear();
        }
    }
}

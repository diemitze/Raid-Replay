using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using UnityEngine;
using HarmonyLib;
using Group=BetterAudio.AudioSourceGroupType;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    internal sealed class EffectCapture
    {
        static EffectCapture live;
        readonly Func<float> clock;
        readonly Dictionary<int,int> indices=new Dictionary<int,int>();
        readonly Dictionary<int,string> bundles=new Dictionary<int,string>();
        readonly Dictionary<int,Cue> scheduled=new Dictionary<int,Cue>();
        readonly HashSet<string> indexed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> keys=new List<string>();
        readonly SoundTape tape=new SoundTape();
        int scan;
        float retry;
        bool warned;

        public static void Install(Harmony h)
        {
            void Hook(Type t,string target,string method)
            {
                var m=AccessTools.DeclaredMethod(t,target,target=="Release" ? Type.EmptyTypes : null);
                if(m==null) throw new MissingMethodException(t.Name,target);
                h.Patch(m,prefix:new HarmonyMethod(typeof(EffectCapture),method));
            }
            Hook(typeof(BetterSource),"Play",nameof(Play));
            Hook(typeof(BetterSource),"PlayScheduled",nameof(Scheduled));
            Hook(typeof(SuperSource),"SetScheduledEndTime",nameof(Ending));
            Hook(typeof(SimpleSource),"SetScheduledEndTime",nameof(Ending));
            Hook(typeof(BetterSource),"Release",nameof(Release));
        }
        public EffectCapture(Func<float> clock)
        {
            this.clock=clock;
            live=this;
        }
        static bool GameEffect(BetterSource s,AudioGroupPreset preset)
        {
            if(!s || !preset || !s.Source1)return false;
            switch(preset.Type)
            {
                case Group.Gunshots: case Group.Weaponry: case Group.Character: case Group.Impacts:
                case Group.Collisions: case Group.Grenades: case Group.Windows: case Group.InteractiveObjects:
                case Group.Speech: case Group.VehicleInSpeech: case Group.Distant:return true;
                default:return false;
            }
        }
        static void Play(BetterSource __instance,AudioClip __0,AudioClip __1,float __2,float __3)
        {
            var a=live;
            if(a==null)return;
            try
            {
                if(!GameEffect(__instance,__instance.Preset))return;
                var source=__instance.Source1;
                float mix=__0 && __1 ? Mathf.Clamp01(__2) : (__0 ? 1f : 0f);
                float now=a.clock();
                var point=__instance.Position;
                float range=source.maxDistance;
                if(__0)a.Emit(__0,point,now,mix*__3,source.pitch,range,false);
                if(__1)a.Emit(__1,point,now,(1-mix)*__3,source.pitch,range,false);
            }
            catch(Exception e){a.Warn(e);}
        }
        static void Scheduled(BetterSource __instance,double __0)
        {
            var a=live;
            if(a==null)return;
            try
            {
                if(!GameEffect(__instance,__instance.Preset))return;
                float at=a.clock()+Mathf.Clamp((float)(__0-AudioSettings.dspTime),0,10);
                void Save(AudioSource s)
                {
                    if(!s || !s.clip)return;
                    a.End(s,at);
                    var cue=a.Emit(s.clip,__instance.Position,at,s.volume,s.pitch,s.maxDistance,s.loop);
                    if(cue!=null)a.scheduled[s.GetInstanceID()]=cue;
                }
                Save(__instance.Source1);
                if(__instance.TryCast<SuperSource>() is { } pair)Save(pair.Source2);
            }
            catch(Exception e){a.Warn(e);}
        }
        static void Ending(BetterSource __instance,double __0)
        {
            var a=live;
            if(a==null)return;
            try
            {
                float at=a.clock()+Mathf.Max(0,(float)(__0-AudioSettings.dspTime));
                a.End(__instance.Source1,at);
                if(__instance.TryCast<SuperSource>() is { } pair)a.End(pair.Source2,at);
            }
            catch(Exception e){a.Warn(e);}
        }
        static void Release(BetterSource __instance)
        {
            if(live!=null)Ending(__instance,0);
        }
        void End(AudioSource s,float at)
        {
            if(!s || !scheduled.TryGetValue(s.GetInstanceID(),out var cue))return;
            cue.Duration=Mathf.Clamp(at-cue.Time,0,cue.Duration);
            scheduled.Remove(s.GetInstanceID());
        }
        public Cue Emit(AudioClip clip,Vector3 position,float now,float volume,float pitch,float range,bool loop)
        {
            if(!clip || !(volume>.001f) || !(pitch>.04f) || !(position.sqrMagnitude<1e12f) ||
               !(clip.length>0 && clip.length<90) || tape.Cues.Count>=SoundTape.Limit)return null;
            int id=clip.GetInstanceID();
            if(!indices.TryGetValue(id,out int index))
            {
                string name=clip.name;
                if(string.IsNullOrEmpty(name) || name.Length>256 || name.IndexOf("music",StringComparison.OrdinalIgnoreCase)>=0 ||
                    tape.Effects.Count>=32000 || clip.samples<1 || clip.frequency<1)return null;
                indices[id]=index=tape.Effects.Count;
                tape.Effects.Add(new Effect{Name=name,Samples=clip.samples,Frequency=clip.frequency});
            }
            var cue=new Cue{Effect=index,Time=now,Position=position,Volume=Mathf.Clamp01(volume),
                Pitch=Mathf.Clamp(pitch,.05f,3),Range=Mathf.Clamp(range,3,5000),Loop=loop,
                Duration=loop ? 30f : Mathf.Clamp(clip.length/pitch,0,120)};
            tape.Cues.Add(cue);
            return cue;
        }
        // Look up only clips already loaded by EFT. Never load a sound into the live raid.
        public void Tick(float now)
        {
            if(now<retry || !Singleton<IEasyAssets>.Instantiated)return;
            try
            {
                var nodes=Singleton<IEasyAssets>.Instance.System.Nodes;
                if(keys.Count==0)
                    foreach(var name in nodes.Keys)if(Allowed(name))keys.Add(name);
                for(int n=0;n<12 && scan<keys.Count;n++,scan++)
                {
                    string key=keys[scan];
                    if(indexed.Contains(key) || !nodes.TryGetValue(key,out var node))continue;
                    var assets=node.Data?.Assets;
                    if(assets==null || assets.Length==0)continue;
                    foreach(var obj in assets)
                        if(obj?.TryCast<AudioClip>() is { } c && c)bundles[c.GetInstanceID()]=key;
                    indexed.Add(key);
                }
                if(scan>=keys.Count){scan=0;retry=now+4;}
            }
            catch(Exception ex){retry=now+8;scan++;Warn(ex);}
        }
        internal static bool Allowed(string key)
        {
            if(string.IsNullOrEmpty(key) || key.Length>512 || key.Contains("..") || key.Contains(":") || key.Contains("\\") ||
               key.IndexOf("music",StringComparison.OrdinalIgnoreCase)>=0)return false;
            return key.StartsWith("assets/content/audio/",StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("assets/content/sounds/",StringComparison.OrdinalIgnoreCase);
        }
        void Warn(Exception e){if(!warned){Plugin.Log.LogWarning("Звуки", e);warned=true;}}
        public void Finish(string folder)
        {
            live=null;
            foreach(var pair in indices)
                if(bundles.TryGetValue(pair.Key,out var key))tape.Effects[pair.Value].Bundle=key;
            tape.Save(folder);
            Plugin.Log.LogInfo($"Звуки • {tape.Cues.Count} событий • {tape.Effects.Count} записей в каталоге");
        }
        public SoundTape Snapshot(float since)
        {
            var copy=new SoundTape();
            foreach(var e in tape.Effects)
                copy.Effects.Add(new Effect{Name=e.Name,Bundle=e.Bundle,Samples=e.Samples,Frequency=e.Frequency});
            foreach(var pair in indices)
                if(bundles.TryGetValue(pair.Key,out var key))copy.Effects[pair.Value].Bundle=key;
            foreach(var cue in tape.Cues)
                if(cue.Time+cue.Duration>since)copy.Cues.Add(cue.Copy());
            return copy;
        }
        public void Cancel(){if(live==this)live=null;}
    }

    internal sealed class ReplaySound : IDisposable
    {
        sealed class Voice
        {
            public Cue Cue;
            public AudioSource Source;
        }
        readonly List<Voice> voices=new List<Voice>();
        readonly SoundTape tape;
        readonly AudioClip[] clips;
        readonly Transform root,lens;
        readonly Task loading;
        readonly AudioListener listener;
        Action release;
        float last=-1,previousRate;
        int next;
        bool disposed;
        public bool Muted;
        public bool Loading=>!loading.IsCompleted;
        public int Resolved {get;private set;}
        public int Count=>tape.Cues.Count;
        public int ActiveVoices=>voices.FindAll(v=>v.Cue!=null).Count;
        public ReplaySound(string folder,WorldGraphics world)
        {
            root=world.Root.transform;
            lens=world.Camera.transform;
            try{tape=SoundTape.Load(folder);}
            catch(Exception e){Plugin.Log.LogWarning("Нет звука", e);tape=new SoundTape();}
            clips=new AudioClip[tape.Effects.Count];
            listener=Object.FindObjectOfType<AudioListener>();
            if(!listener)listener=lens.gameObject.AddComponent<AudioListener>();
            loading=Load();
        }
        async Task Load()
        {
            if(Count==0)return;
            try
            {
                var keys=new HashSet<string>();
                if(Singleton<IEasyAssets>.Instantiated)
                {
                    var assets=Singleton<IEasyAssets>.Instance;
                    foreach(var e in tape.Effects)
                        if(EffectCapture.Allowed(e.Bundle) && assets.System.Nodes.ContainsKey(e.Bundle))keys.Add(e.Bundle);
                    if(keys.Count>0)
                    {
                        var token=assets.Retain(GameThread.Keys(keys),null,Il2CppSystem.Threading.CancellationToken.None);
                        release=()=>token.Release();
                        await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                    }
                }
            }
            catch(Exception ex){Plugin.Log.LogWarning("Загрузка звуков", ex);}
            finally{ if(disposed) ReleaseAssets(); }
            if(disposed)return;
            try
            {
                ResolveClips();
                Plugin.Log.LogInfo($"Звуки EFT • доступно {Resolved} из {clips.Length} • событий {Count}");
            }
            catch(Exception e){Plugin.Log.LogWarning("Звуки", e);}
        }
        public void ResolveClips()
        {
            if(Resolved==clips.Length || disposed)return;
            var found=new Dictionary<(string,int,int),AudioClip>();
            foreach(var c in Resources.FindObjectsOfTypeAll<AudioClip>())
                if(c) found[(c.name,c.samples,c.frequency)]=c;
            for(int i=0;i<clips.Length;i++)
            {
                if(clips[i])continue;
                var e=tape.Effects[i];
                if(e.Bundle.IndexOf("music",StringComparison.OrdinalIgnoreCase)>=0 ||
                    e.Name.IndexOf("music",StringComparison.OrdinalIgnoreCase)>=0)continue;
                if(found.TryGetValue((e.Name,e.Samples,e.Frequency),out var clip))
                {
                    clips[i]=clip;
                    Resolved++;
                }
            }
        }
        void ReleaseAssets(){var a=release;release=null;a?.Invoke();}
        Voice Free()
        {
            foreach(var v in voices)if(v.Cue==null)return v;
            if(voices.Count>=64)return null;
            var obj=new GameObject("RaidReplay • звук");
            obj.transform.SetParent(root,false);
            var audio=obj.AddComponent<AudioSource>();
            audio.playOnAwake=false;
            audio.dopplerLevel=0;
            audio.spatialBlend=1;
            audio.rolloffMode=AudioRolloffMode.Logarithmic;
            var voice=new Voice{Source=audio};
            voices.Add(voice);
            return voice;
        }
        public void Silence()
        {
            foreach(var v in voices)if(v.Cue!=null)
            {
                if(v.Source){v.Source.Stop();v.Source.clip=null;}
                v.Cue=null;
            }
            last=-1;
        }
        bool reportWarning;
        readonly Dictionary<Cue,Func<float,AudioClip>> detonations=new();
        public void AddBurst(Flight flight,Func<float,AudioClip> select)
        {
            var sample=flight.Points[^1];
            // Some sound backends do send a normal BetterSource explosion.
            // Ignore ricochets, the pin and bounces when checking for doubles.
            foreach(var c in tape.Cues)
            {
                if(c.Effect<0 || Math.Abs(c.Time-sample.Time)>.2f || !clips[c.Effect] ||
                    (c.Position-sample.Position).sqrMagnitude>9)continue;
                string name=tape.Effects[c.Effect].Name;
                if(name.Contains("expl",StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("grenade_flash",StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("grenade_smoke_start",StringComparison.OrdinalIgnoreCase))return;
            }
            var cue=new Cue{Effect=-1,Time=sample.Time,Position=sample.Position,Volume=1,Pitch=1,Range=550,Duration=10};
            detonations.Add(cue,select);
            tape.Cues.Add(cue);
        }
        public void OrderBursts()
        {
            if(detonations.Count>0)tape.Cues.Sort((a,b)=>a.Time.CompareTo(b.Time));
        }
        readonly HashSet<int> playingGuns=new(),missingGuns=new();
        int reports;
        public void Report(Shot shot,ShotAudio gun,bool indoor,float rate,int seed)
        {
            if(disposed || Muted || !listener || gun==null) return;
            try
            {
                var origin=shot.Points[0];
                var delta=origin-lens.position;
                float distance=delta.magnitude;
                if(distance>350f)return;
                // Don't double an existing shot recorded by a legacy BetterSource emitter.
                for(int j=next-1;j>=0 && tape.Cues[j].Time>shot.Time-.08f;--j)
                {
                    var c=tape.Cues[j];
                    if(c.Effect<0 || c.Time>shot.Time+.08f || !clips[c.Effect] || (c.Position-origin).sqrMagnitude>4f) continue;
                    if(tape.Effects[c.Effect].Bundle?.StartsWith("assets/content/audio/banks/",StringComparison.OrdinalIgnoreCase)==true)return;
                }
                var clip=gun.Clip(distance,indoor,seed);
                if(!clip)
                {
                    if(missingGuns.Add(shot.Actor))Plugin.Log.LogWarning("Нет клипа выстрела • участник "+shot.Actor);
                    return;
                }
                var v=Free();
                if(v==null)return;
                var source=v.Source;
                var receiver=listener.transform;
                source.transform.position=receiver.position+receiver.rotation*(Quaternion.Inverse(lens.rotation)*delta);
                source.loop=false;
                source.pitch=Mathf.Clamp(rate,.05f,3);
                source.volume=.75f;
                source.maxDistance=350f;
                source.minDistance=10f;
                source.clip=clip;
                source.Play();
                reports++;
                if(playingGuns.Add(shot.Actor))
                    Plugin.Log.Game.LogInfo($"Выстрел • участник {shot.Actor} • {shot.Time:F2} с • {clip.name}");
                v.Cue=new Cue{Position=origin,Time=shot.Time,Duration=Math.Min(clip.length,4f)};
            }
            catch(Exception e)
            {
                if(!reportWarning) Plugin.Log.LogWarning("Воспроизведение выстрела", e);
                reportWarning=true;
            }
        }
        public void Sync(float time,float rate,bool paused)
        {
            if(disposed || Loading || !listener)return;
            if(paused || Muted){Silence();return;}
            if(last<0 || time<last || time-last>.35f*rate || previousRate!=rate)
            {
                Silence();
                int lo=0,hi=Count;
                while(lo<hi){int m=(lo+hi)/2;if(tape.Cues[m].Time<time-120)lo=m+1;else hi=m;}
                next=lo;
            }
            previousRate=rate; last=time;
            var receiver=listener.transform;
            void Move(Voice v)
            {
                // Leave the menu listener untouched. Project recorded world offsets into its space.
                Vector3 p=Quaternion.Inverse(lens.rotation)*(v.Cue.Position-lens.position);
                v.Source.transform.position=receiver.position+receiver.rotation*p;
            }
            foreach(var v in voices)
            {
                if(v.Cue==null)continue;
                if(time>=v.Cue.Time+v.Cue.Duration){v.Source.Stop();v.Source.clip=null;v.Cue=null;}
                else Move(v);
            }
            while(next<Count && tape.Cues[next].Time<=time)
            {
                var cue=tape.Cues[next++];
                float distance=(cue.Position-lens.position).magnitude;
                if(time-cue.Time>=cue.Duration || distance>cue.Range)continue;
                var clip=cue.Effect<0 ? detonations[cue](distance) : clips[cue.Effect];
                if(!clip || (cue.Effect<0 && time-cue.Time>=clip.length))continue;
                var v=Free(); if(v==null)continue;
                v.Cue=cue;Move(v);
                var a=v.Source;
                a.clip=clip; a.loop=cue.Loop;
                a.pitch=Mathf.Clamp(cue.Pitch*rate,.05f,3);
                a.volume=cue.Volume*.72f;
                a.maxDistance=cue.Range;
                a.minDistance=Mathf.Clamp(cue.Range*.06f,1.3f,12);
                float t=(time-cue.Time)*cue.Pitch;
                if(t>.02f && clip.samples>1)a.timeSamples=(int)(t*clip.frequency)%clip.samples;
                a.Play();
            }
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            Silence();
            if(!Loading)ReleaseAssets();
            Plugin.Log.LogInfo($"Добавлено звуков выстрелов • {reports} • стрелков {playingGuns.Count}");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace RaidReplay
{
    // Resolve only clips from the installed game. The sampler has transforms and
    // an Animator, with no renderer, player, controller, audio or gameplay script.
    internal sealed class GameLocomotion : IDisposable
    {
        const string Bundle="assets/content/characters/animations/character_animations.bundle";
        readonly Task loading;
        internal bool Loading=>!loading.IsCompleted;
        internal readonly ClipCycle[] Cycles=new ClipCycle[Locomotion.Count];
        bool disposed;
        internal GameLocomotion()=>loading=Load();
        public void Dispose()=>disposed=true;

        static Transform[] BuildRig(GameObject target)
        {
            Transform Child(Transform parent,string name)
            {
                var joint=new GameObject(name).transform;
                joint.SetParent(parent,false);
                return joint;
            }
            var root=Child(target.transform,"Root_Joint");
            string[] names={"Pelvis","Spine1","Spine2","Spine3",
                "LThigh1","LThigh2","LCalf","LFoot","LToe",
                "RThigh1","RThigh2","RCalf","RFoot","RToe"};
            var joints=new Transform[names.Length];
            for(int i=0;i<names.Length;i++)
                joints[i]=Child(i==0 ? root : joints[ClipCycle.Parent[i]],"Base Human"+names[i]);
            return joints;
        }

        static ClipCycle Sample(PlayableGraph graph,PlayableOutputHandle output,Transform[] joints,AnimationClip clip)
        {
            float length=clip.length;
            int frames=Math.Clamp((int)MathF.Round(length*clip.frameRate),12,120);
            var handle=AnimationClipPlayable.Create(graph,clip).GetHandle();
            handle.Play();
            handle.SetSpeed(0);
            output.SetSourcePlayable(handle,0);
            var cycle=new ClipCycle(frames);
            float motion=0;
            for(int i=0;i<frames;i++)
            {
                handle.SetTime((double)i*length/frames);
                graph.Evaluate(0);
                for(int j=0;j<joints.Length;j++)
                {
                    var p=joints[j].localPosition;
                    var r=joints[j].localRotation;
                    var pos=new V(p.x,p.y,p.z);
                    var rot=new Q(r.x,r.y,r.z,r.w);
                    if(!(pos.LengthSquared() is >.000001f and <2.5f && rot.LengthSquared() is >.99f and <1.01f))
                        throw new InvalidOperationException("Не привязана кость "+joints[j].name);
                    cycle.Keys[i*joints.Length+j]=new ClipCycle.Joint(pos,rot);
                    if(j==6 || j==11)
                        motion=MathF.Max(motion,1-MathF.Abs(Q.Dot(cycle.Keys[j].Rotation,rot)));
                }
            }
            if(motion<.0001f)throw new InvalidOperationException("Нет движения коленей");
            return cycle;
        }

        async Task Load()
        {
            Action release=null;
            GameObject target=null;
            PlayableGraph graph=default;
            bool created=false;
            try
            {
                var assets=Singleton<IEasyAssets>.Instance;
                if(assets==null || !assets.System.Nodes.ContainsKey(Bundle))
                    throw new InvalidOperationException("Нет "+Bundle);
                var token=assets.Retain(GameThread.Keys(new[]{Bundle}),null,Il2CppSystem.Threading.CancellationToken.None);
                release=()=>token.Release();
                await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                if(disposed)return;

                var names=new Dictionary<string,int>(StringComparer.Ordinal);
                var clips=new AnimationClip[Cycles.Length];
                for(int i=0;i<clips.Length;i++)names.Add(Locomotion.Name(i),i);
                int found=0;
                void Include(AnimationClip clip)
                {
                    if(!clip || !names.TryGetValue(clip.name,out int id) || clips[id])return;
                    // Some first-person and lean variants share names but use longer cycles.
                    float duration=id>=40 ? 1.2f : id is >=24 and <32 ? 56f/30 : 1.6f;
                    if(MathF.Abs(clip.length-duration)>.025f)return;
                    clips[id]=clip;
                    found++;
                }
                // Multiple FBXs have identical clip names (one-handed sprint, lean,
                // first person). Prefer the exact third-person file when still mounted.
                var data=assets.System.Nodes[Bundle].Data;
                var bundle=data?.TryCast<EasyBundle>()?._bundle;
                if(bundle)
                {
                    try
                    {
                        var type=Il2CppInterop.Runtime.Il2CppType.Of<AnimationClip>();
                        for(int i=0;i<clips.Length;i++)
                        {
                            string file=Locomotion.Name(i).Replace("crouch_run_aim_","crouch_run_");
                            var parts=bundle.LoadAssetWithSubAssets_Internal("assets/content/characters/animations/"+file+".fbx",type);
                            if(parts==null)continue;
                            foreach(var part in parts)
                                if(part && part.name==Locomotion.Name(i))Include(part.TryCast<AnimationClip>());
                        }
                    }
                    catch(Exception e){Plugin.Log.LogWarning("Клипы EFT • поиск по имени файла",e);}
                }
                var entries=data?.Assets;
                if(found<clips.Length && entries!=null)
                    foreach(var entry in entries)if(entry)Include(entry.TryCast<AnimationClip>());
                // Unity also exposes FBX sub-assets outside the top-level asset list.
                if(found<clips.Length)
                    foreach(var clip in Resources.FindObjectsOfTypeAll<AnimationClip>())Include(clip);
                if(found==0)throw new InvalidOperationException("Не найдены клипы движения");

                target=new GameObject("RaidReplay • EFT motion");
                var joints=BuildRig(target);
                var animator=target.AddComponent<Animator>();
                animator.applyRootMotion=false;
                animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                graph=PlayableGraph.Create("RaidReplay locomotion");
                created=true;
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output=AnimationPlayableOutput.Create(graph,"EFT",animator).GetHandle();
                output.SetWeight(1);
                graph.Play();
                int loaded=0;
                bool warned=false;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int i=0;i<clips.Length;i++)
                {
                    if(disposed)return;
                    if(!clips[i])continue;
                    try
                    {
                        Cycles[i]=Sample(graph,output,joints,clips[i]);
                        loaded++;
                    }
                    catch(Exception ex)
                    {
                        if(!warned)Plugin.Log.LogWarning("Клип EFT • "+Locomotion.Name(i),ex);
                        warned=true;
                    }
                    if(timer.ElapsedMilliseconds>=5)
                    {
                        await GameThread.NextFrame();
                        timer.Restart();
                    }
                }
                if(loaded<clips.Length)
                {
                    var missing=new List<string>();
                    for(int i=0;i<clips.Length;i++)if(Cycles[i]==null)missing.Add(Locomotion.Name(i));
                    Plugin.Log.LogWarning("Недоступны клипы EFT • "+string.Join(", ",missing));
                }
                Plugin.Log.LogInfo($"Анимации EFT • загружено {loaded}/{clips.Length} • {Bundle}");
            }
            catch(Exception e){Plugin.Log.LogWarning("Анимации EFT • сохранены исходные позы",e);}
            finally
            {
                try {if(created && graph.IsValid())graph.Destroy();}
                catch(Exception e){Plugin.Log.LogWarning("Остановка анимаций EFT",e);}
                if(target)UnityEngine.Object.Destroy(target);
                release?.Invoke();
            }
        }
    }
}

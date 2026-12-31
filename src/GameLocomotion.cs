using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using AnimationEventSystem;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.AnimatedInteractionsSubsystem.States;
using HarmonyLib;
using Il2CppInterop.Common.Attributes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    // One retained controller per rig, shared by all detached models. Do not
    // instantiate the player prefab, MovementContext, a firearm controller,
    // a game session or a simulated inventory.
    internal sealed class GameLocomotion : IDisposable
    {
        readonly Dictionary<CharacterRig,RuntimeAnimatorController> loaded=new();
        readonly List<Action> releases=new();
        readonly Task loading;
        readonly Harmony gate=new("local.raidreplay.animation");
        static readonly HashSet<IntPtr> owned=new();
        bool patched,disposed;
        internal bool Loading=>!loading.IsCompleted;
        internal GameLocomotion(RaidInfo info)=>loading=Load(info);

        // These behaviours normally notify the raid's movement, action and
        // interaction systems. Only silence animators owned by this viewer.
        // Animation curves, blend trees, layer masks and transitions still run.
        static bool Permit(Animator __0)=>__0==null || !owned.Contains(__0.Pointer);
        internal static void Attach(Animator animator)=>owned.Add(animator.Pointer);
        internal static void Detach(IntPtr pointer)=>owned.Remove(pointer);

        static List<MethodInfo> Callbacks()
        {
            var methods=new List<MethodInfo>();
            foreach(var t in new[]{typeof(PlayerStateContainer),typeof(AnimationEventsStateBehaviour),
                                    typeof(InteractionStateContainer),typeof(LActionState),
                                    typeof(DefaultNamespace.LayerWeightStateController)})
                foreach(var m in t.GetMethods(BindingFlags.Instance|BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic))
                {
                    if(m.Name is not ("OnStateEnter" or "OnStateUpdate" or "OnStateMove" or "OnStateExit"))continue;
                    if(m.ReturnType!=typeof(void) || m.GetParameters() is not [{ParameterType:var first},_,_] ||
                       first!=typeof(Animator) || m.IsDefined(typeof(SharedBodyAttribute),false))
                        throw new InvalidOperationException("Animator callback "+t.Name+"."+m.Name);
                    methods.Add(m);
                }
            if(methods.Count==0)throw new InvalidOperationException("No EFT state callbacks");
            return methods;
        }

        void InstallGate()
        {
            var prefix=new HarmonyMethod(typeof(GameLocomotion),nameof(Permit)){priority=Priority.First};
            var callbacks=Callbacks();
            patched=true;
            foreach(var method in callbacks)gate.Patch(method,prefix:prefix);
            Plugin.Log.Note($"EFT animation | isolated callbacks={callbacks.Count}");
        }

        async Task Load(RaidInfo info)
        {
            try
            {
                InstallGate();
                var wanted=new HashSet<CharacterRig>{CharacterRig.Player};
                for(int actor=0;actor<info.Actors.Count;++actor)
                    wanted.Add(Resolve(info,actor));
                var assets=Singleton<IEasyAssets>.Instance;
                foreach(var rig in wanted)
                {
                    if(disposed)return;
                    try { await LoadOne(assets,rig); }
                    catch(Exception ex) { Plugin.Log.LogWarning("Контроллер движения EFT • "+rig,ex); }
                }
                if(!loaded.ContainsKey(CharacterRig.Player) && !disposed && !wanted.Contains(CharacterRig.Classic))
                    await LoadOne(assets,CharacterRig.Classic);
                if(!disposed)Plugin.Log.LogInfo($"Контроллеры EFT • загружено {loaded.Count} • нужны {string.Join(", ",wanted)}");
            }
            catch(Exception e){Plugin.Log.LogWarning("Загрузка анимаций EFT",e);}
            finally{if(disposed)ReleaseAssets();}
        }

        async Task LoadOne(IEasyAssets assets,CharacterRig rig)
        {
            string path=CharacterControllers.Asset(rig), key=path+".bundle", name=CharacterControllers.Name(rig);
            bool Accept(Object candidate)
            {
                if(!candidate || !string.Equals(candidate.name,name,StringComparison.OrdinalIgnoreCase))return false;
                var controller=candidate.TryCast<RuntimeAnimatorController>();
                if(!controller)return false;
                loaded[rig]=controller;
                Plugin.Log.Note($"EFT animation | rig={rig} controller={controller.name}");
                return true;
            }
            if(assets!=null && assets.System.Nodes.ContainsKey(key))
            {
                var token=assets.Retain(GameThread.Keys(new[]{key}),null,Il2CppSystem.Threading.CancellationToken.None);
                releases.Add(()=>token.Release());
                await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                if(disposed)return;
                var data=assets.System.Nodes[key].Data;
                var entries=data?.Assets;
                if(entries!=null)foreach(var entry in entries)if(Accept(entry))return;
                var bundle=data?.TryCast<EasyBundle>()?._bundle;
                if(bundle)
                {
                    var all=bundle.LoadAssetWithSubAssets_Internal(path+".controller",
                        Il2CppInterop.Runtime.Il2CppType.Of<RuntimeAnimatorController>());
                    if(all!=null)foreach(var entry in all)if(Accept(entry))return;
                }
            }
            foreach(var controller in Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>())
                if(Accept(controller))return;
            throw new InvalidOperationException("EFT • "+key);
        }

        internal static CharacterRig Resolve(RaidInfo info,int actor)
        {
            var rig=info.Actors[actor]?.Rig ?? CharacterRig.Unknown;
            return rig!=CharacterRig.Unknown && Enum.IsDefined(rig) ? rig :
                actor==info.LocalActor ? CharacterRig.Player : CharacterRig.Bot;
        }

        internal RuntimeAnimatorController For(CharacterRig rig)
        {
            if(disposed)return null;
            if(loaded.TryGetValue(rig,out var exact) && exact)return exact;
            if(rig is CharacterRig.Boar or CharacterRig.Tagilla && loaded.TryGetValue(CharacterRig.Bot,out var bot) && bot)return bot;
            if(loaded.TryGetValue(CharacterRig.Player,out var player) && player)return player;
            if(loaded.TryGetValue(CharacterRig.Classic,out var classic) && classic)return classic;
            foreach(var c in loaded.Values)if(c)return c;
            return null;
        }

        void ReleaseAssets()
        {
            loaded.Clear();
            foreach(var release in releases)
                try{release();}catch(Exception e){Plugin.Log.LogWarning("Выгрузка анимаций",e);}
            releases.Clear();
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            if(patched)
            {
                try { gate.UnpatchSelf(); }
                catch(Exception e){Plugin.Log.LogWarning("Отключение фильтра анимаций",e);}
            }
            owned.Clear();
            if(loading.IsCompleted)ReleaseAssets();
        }
    }
}

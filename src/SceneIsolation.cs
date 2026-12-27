using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Common.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RaidReplay
{
    internal static partial class SceneIsolation
    {
        static readonly HashSet<int> indices=new HashSet<int>();
        static readonly HashSet<int> owned=new HashSet<int>();
        static Harmony scope;
        static int pending=-1;
        static readonly HashSet<string> messages=new HashSet<string>{"Awake","OnEnable","OnDisable","OnDestroy"};

        // SceneManager.sceneLoaded is too late to prevent LocationScene.Awake from
        // registering loot, triggers and interactive objects. Suppress those callbacks
        // just on the added location, including the matching destruction callbacks.
        static bool Permit(MonoBehaviour __instance)
        {
            if(scope==null || !__instance) return true;
            var go=__instance.gameObject;
            if(!go) return true;
            Scene s=go.scene;
            return !owned.Contains(s.handle) && (pending<0 || s.buildIndex!=pending);
        }

        static HashSet<MethodBase> Collect(IEnumerable<int> planned)
        {
            var methods=new HashSet<MethodBase>();
            var visited=new HashSet<Type>();
            var selected = new HashSet<string> { typeof(LocationScene).AssemblyQualifiedName };
            foreach(int index in planned)
            {
                if(!SceneScripts.TryGetValue(index,out var scripts))
                    throw new InvalidOperationException(Language.Pick("Неизвестная сцена EFT ", "Unknown EFT scene ")+index);
                foreach(byte id in scripts) selected.Add(Components[id]);
            }
            foreach(var name in selected)
            {
                Type type=Type.GetType(name,throwOnError:true);
                while(type!=null && type!=typeof(MonoBehaviour) && typeof(MonoBehaviour).IsAssignableFrom(type) && visited.Add(type))
                {
                    if(!type.IsGenericType)
                    {
                        foreach(var m in type.GetMethods(BindingFlags.Instance|BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic))
                        {
                            if(!messages.Contains(m.Name) || m.IsAbstract || m.ReturnType!=typeof(void) ||
                                m.GetParameters().Length!=0) continue;
                            // A shared native body can run for unrelated objects. A Unity null
                            // check in Permit is already too late for such a receiver.
                            if(m.IsDefined(typeof(SharedBodyAttribute),false)) continue;
                            methods.Add(m);
                        }
                    }
                    type=type.BaseType;
                }
            }
            if(!methods.Contains(AccessTools.Method(typeof(LocationScene),"Awake")))
                throw new InvalidOperationException(Language.Pick("Нельзя изолировать игровые объекты этой версии EFT.", "Cannot isolate objects in this EFT version."));
            return methods;
        }

        public static void Begin(IEnumerable<int> planned)
        {
            if(scope!=null) throw new InvalidOperationException(Language.Pick("Предыдущая локация ещё выгружается.", "The previous map is still unloading."));
            var methods=Collect(planned);
            indices.UnionWith(planned);
            scope=new Harmony("local.raidreplay.scene");
            var gate=new HarmonyMethod(typeof(SceneIsolation),nameof(Permit)){priority=Priority.First};
            try
            {
                foreach(var m in methods) scope.Patch(m,prefix:gate);
                Plugin.Log.LogInfo("Защита сцен • обработчиков "+methods.Count);
            }
            catch {End(); throw;}
        }
        public static void Expect(int index)
        {
            if(!indices.Contains(index) || SceneManager.GetSceneByBuildIndex(index).isLoaded)
                throw new InvalidOperationException(Language.Pick("Сцена уже открыта игрой. Просмотр остановлен.", "Scene already open in the game. Playback stopped."));
            pending=index;
        }
        public static bool Claim(Scene scene)
        {
            if(pending<0 || scene.buildIndex!=pending) return false;
            owned.Add(scene.handle);
            pending=-1;
            return true;
        }
        public static void End()
        {
            try {scope?.UnpatchSelf();}
            finally {scope=null; pending=-1; owned.Clear(); indices.Clear();}
        }
    }
}

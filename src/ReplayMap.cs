using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Comfort.Common;
using Diz.Resources;
using EFT;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    // EFT 1.3.5.1.48982 uses built-in levels described by small scene presets.
    // The local replay never enters TarkovApplication.LoadMapAndData, matchmaking
    // or LocalGameCreate. No GameWorld, loot table, bot controller or session result.
    internal sealed class ReplayMap : IDisposable
    {
        readonly List<Scene> scenes=new List<Scene>();
        readonly List<Renderer> geometry=new List<Renderer>();
        readonly List<Terrain> terrains=new List<Terrain>();
        Material groundMaterial;
        readonly List<float> terrainErrors=new List<float>();
        readonly List<bool> terrainDetails=new List<bool>();
        readonly int foliage=LayerMask.NameToLayer("Foliage");
        readonly List<Light> lights=new List<Light>();
        internal readonly Dictionary<string,Transform> Doors=new Dictionary<string,Transform>();
        internal readonly LabCylinders Cylinders=new();
        readonly List<Material[]> oldMaterials=new List<Material[]>();
        readonly Dictionary<int,Material[]> plain=new Dictionary<int,Material[]>();

        readonly Il2CppSystem.Collections.Generic.List<Collider> colliders=new();
        readonly Il2CppSystem.Collections.Generic.List<Renderer> renderers=new();
        readonly Il2CppSystem.Collections.Generic.List<Rigidbody> bodies=new();
        readonly Il2CppSystem.Collections.Generic.List<Behaviour> behaviours=new();
        readonly Il2CppSystem.Collections.Generic.List<GameObject> roots=new();
        Material matte;
        Action release;
        Task opening,closing;
        bool stopping,isolated,tactical;
        Exception setupError;
        int layer,detail;
        public string Progress {get;private set;}
        public int LoadedCount=>scenes.Count;
        public bool Intact
        {
            get
            {
                if(scenes.Count==0)return false;
                foreach(var s in scenes)if(!s.isLoaded)return false;
                return true;
            }
        }
        public bool Busy=>opening!=null && (closing==null || !closing.IsCompleted);
        public static ResourceKey Preset(string location)
        {
            ResourceKey Key(string path,string name)=>new ResourceKey{path="maps/"+path+".bundle",rcid=name+".scenespreset.asset"};
            switch(location?.Trim().ToLowerInvariant())
            {
                case "bigmap":case "customs":return Key("customs_preset","bigmap");
                case "factory4_day":case "factory":return Key("factory_day_preset","factory_day");
                case "factory4_night":return Key("factory_night_preset","factory_night");
                case "icebreaker":return Key("icebreaker","icebreaker");
                case "terminal":return Key("terminal_preset","terminal");
                case "laboratory_dark":return Key("laboratory_dark_preset","laboratory_dark");
                case "laboratory_event":return Key("laboratory_event_preset","laboratory_event");
                case "sandbox_start":return Key("sandbox_start_preset","sandbox_sl");
                case "interchange":return Key("shopping_mall","shopping_mall");
                case "laboratory":return Key("laboratory_preset","laboratory");
                case "labyrinth":return Key("labyrinth_preset","labyrinth");
                case "lighthouse":return Key("lighthouse_preset","lighthouse");
                case "rezervbase":case "reservebase":return Key("rezerv_base_preset","rezerv_base");
                case "sandbox_high":return Key("sandbox_high_preset","sandbox_high");
                case "sandbox":return Key("sandbox_preset","sandbox");
                case "shoreline":return Key("shoreline_preset","shoreline");
                case "tarkovstreets":return Key("city_preset","city");
                case "woods":return Key("woods_preset","woods");
                default:throw new InvalidDataException(Language.Pick("Нет штатного набора сцен для этой локации.", "No scene list for this map."));
            }
        }
        static readonly HashSet<string> Exclude=new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {"scripts","ai","navmesh","loot","sound","quests","quest","culling","design","designmain","designstuff","spawn","spawns","bots","cutscene","levelborders"};
        // Only these two scenes contain the Lab's interactive cylinder meshes.
        // They are isolated like the map, then filtered again per renderer.
        static bool CylindersOnly(string path) => path is
            "Assets/Content/Locations/Laboratory/Laboratory_DesignStuff.unity" or
            "Assets/Content/Locations/Laboratory_Event/Laboratory_Event_DesignStuff.unity";
        internal static bool IsVisual(string path)
        {
            if(CylindersOnly(path))return true;
            if(string.IsNullOrEmpty(path) || !path.StartsWith("Assets/Content/Locations/",StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase) || path.Contains(".."))return false;
            foreach(string word in Path.GetFileNameWithoutExtension(path).Split('_'))
                if(Exclude.Contains(word))return false;
            return true;
        }

        internal static List<int> Plan(ScenesPreset preset,bool raidView)
        {
            var byPath=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<SceneManager.sceneCountInBuildSettings;i++) byPath[SceneUtility.GetScenePathByBuildIndex(i)]=i;
            var order=new List<int>();
            var seen=new HashSet<ScenesPreset>();
            void Visit(ScenesPreset p)
            {
                if(!p || !seen.Add(p)) return;
                foreach(var k in p.ScenesResourceKeys)
                {
                    string path=k.ToAssetName();
                    if(raidView && byPath.TryGetValue(path,out var env) && SceneIsolation.FilmEnvironment(env))
                    {
                        if(!order.Contains(env))order.Add(env);
                        continue;
                    }
                    if(k.onlyOffline && !CylindersOnly(path))continue;
                    if(!IsVisual(path))continue;
                    if(!byPath.TryGetValue(path,out var index))throw new InvalidDataException(Language.Pick("Сцена отсутствует в клиенте: ", "Scene missing from client: ")+path);
                    if(!order.Contains(index))order.Add(index);
                }
                if(p.ChildPresets!=null)foreach(var child in p.ChildPresets)Visit(child);
            }
            Visit(preset);
            if(order.Count==0) throw new InvalidDataException(Language.Pick("Клиент не нашёл сцены локации.", "No map scenes found."));
            return order;
        }
        async Task<ScenesPreset> Resolve(ResourceKey key)
        {
            if(Singleton<IEasyAssets>.Instantiated)
            {
                var assets=Singleton<IEasyAssets>.Instance;
                var token=assets.Retain(GameThread.Keys(new[]{key.path}),null,Il2CppSystem.Threading.CancellationToken.None);
                release=()=>token.Release();
                await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                var assetsInBundle=assets.System.Nodes[key.path].Data.Assets;
                bool Matches(ScenesPreset preset) => preset &&
                    string.Equals(preset.name+".asset",key.rcid,StringComparison.OrdinalIgnoreCase);
                if(assetsInBundle!=null) foreach(var obj in assetsInBundle)
                    if(obj?.TryCast<ScenesPreset>() is { } p && Matches(p))return p;

                // After a live raid the preset may still be loaded outside the bundle cache.
                foreach(var preset in Resources.FindObjectsOfTypeAll<ScenesPreset>())
                    if(Matches(preset))return preset;

                var resolved=assets.GetAsset<Object>(key)?.TryCast<ScenesPreset>();
                if(resolved)return resolved;
                throw new InvalidDataException(Language.Pick("EFT не нашла набор сцен ", "EFT could not find the scene list for ")+key.path);
            }
            throw new InvalidOperationException(Language.Pick("Служба ресурсов EFT ещё не готова.", "EFT resource service is still loading."));
        }
        Vector3? hitCenter;
        float hitRange;
        readonly List<int> omitted = new();
        readonly List<(Renderer renderer, Vector3 min, Vector3 max, bool visible)> localMeshes = new();
        internal readonly List<HitFraming.Box> Obstacles = new();
        internal HitSight Sight { get; private set; }
        bool boundsReady;
        public bool Covers(Vector3 center, float range)
        {
            foreach (int id in omitted) if (HitCells.Near(id, center, range)) return false;
            return true;
        }

        public void Focus(Vector3 center, float range)
        {
            hitCenter = center;
            hitRange = range;
            Obstacles.Clear();
            int drawn = 0;
            float obstacleRange = Math.Max(12,range-20);
            for (int i=0; i<localMeshes.Count; i++)
            {
                var (renderer, min, max, wasVisible) = localMeshes[i];
                // Query after all additive scenes have settled. An empty or
                // invalid box is not evidence that a surface is out of range.
                if (!boundsReady)
                {
                    if (!renderer) continue;
                    var box = renderer.bounds;
                    min = box.min;
                    max = box.max;
                    localMeshes[i] = (renderer,min,max,true);
                }
                float w=max.x-min.x, h=max.y-min.y, l=max.z-min.z;
                float size2=w*w+h*h+l*l;
                if (!(size2 > .000001f)) continue;
                float x = Math.Max(0, Math.Max(min.x-center.x, center.x-max.x));
                float y = Math.Max(0, Math.Max(min.y-center.y, center.y-max.y));
                float z = Math.Max(0, Math.Max(min.z-center.z, center.z-max.z));
                float d2=x*x+y*y+z*z;
                bool visible = d2 <= range*range;
                if (visible) drawn++;
                // Large combined meshes often enclose entire rooms. Keep local
                // objects and flat walls/floors, skipping small clutter.
                if (visible && size2>.6f && (size2<256 || Math.Min(w,Math.Min(h,l))<.5f)
                    && (h>.35f || w*l>2) && d2<=obstacleRange*obstacleRange)
                    Obstacles.Add(new HitFraming.Box(min,max));
                if (visible == wasVisible || !renderer) continue;
                renderer.enabled = visible;
                localMeshes[i] = (renderer, min, max, visible);
            }
            if (!boundsReady)
                Plugin.Log.Note($"Hit map | nearby={drawn} total={localMeshes.Count}");
            boundsReady = true;
            foreach (var light in lights)
            {
                if (!light || light.type == LightType.Directional) continue;
                float radius = range + light.range;
                light.enabled = (light.transform.position-center).sqrMagnitude <= radius*radius;
            }
            foreach (var terrain in terrains)
            {
                if (!terrain) continue;
                terrain.treeDistance = range;
                terrain.detailObjectDistance = range;
            }
        }

        public Task Load(RaidInfo info,WorldGraphics world,Vector3? focus=null,float range=0)
        {
            if(Busy)throw new InvalidOperationException(Language.Pick("Дождитесь выгрузки предыдущего повтора.", "Wait for the previous replay to unload."));
            stopping=tactical=false;closing=null;setupError=null;
            layer=world.Layer;detail=world.DetailLayer;
            hitCenter=focus;
            hitRange=range;
            Sight=focus.HasValue ? new HitSight() : null;
            opening=Open(info,world);
            return opening;
        }
        async Task Open(RaidInfo info,WorldGraphics world)
        {
            raidEnvironment=world.RaidView;
            labLights=raidEnvironment && LabLights.Supports(info.Map) ? new LabLights() : null;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            Progress=Language.Pick("Чтение набора сцен EFT", "Reading EFT scene list");
            var preset=await Resolve(Preset(info.Map));
            if(stopping)return;
            var order=Plan(preset,world.RaidView);
            if (hitCenter is Vector3 center)
            {
                foreach (int id in order) if (!HitCells.Near(id, center, hitRange)) omitted.Add(id);
                order.RemoveAll(omitted.Contains);
                Plugin.Log.Note($"Hit map | selected={order.Count} skipped={omitted.Count}");
            }
            Plugin.Log.LogInfo($"План загрузки • {ReplayLog.Map(info.Map)} • сцен {order.Count}");
            foreach(int index in order)
                if(SceneManager.GetSceneByBuildIndex(index).isLoaded)throw new InvalidOperationException(Language.Pick("Эта локация уже открыта игрой.", "This map is already open in the game."));
            Progress=Language.Pick("Изоляция сцен от игрового рейда", "Isolating scenes from live raids");
            await GameThread.NextFrame();
            if(stopping)return;
            SceneIsolation.Begin(order);
            isolated=true;
            onScene=OnScene;
            SceneManager.sceneLoaded+=onScene;
            for(int i=0;i<order.Count && !stopping;i++)
            {
                int index=order[i];
                var path=SceneUtility.GetScenePathByBuildIndex(index);
                Progress=Language.Pick("Загрузка сцен EFT   ", "Loading EFT scenes   ")+(i+1)+" / "+order.Count;
                Plugin.Log.LogDebug($"Сцена {i+1}/{order.Count} • {index} • {path}");
                SceneIsolation.Expect(index);
                Plugin.Log.Note($"Scene {i+1}/{order.Count} index={index}");
                int before=scenes.Count;
                try
                {
                    await GameThread.Wait(ModernLoadScenesFromPreset.LoadScene(path,LoadSceneMode.Additive,null));
                }
                catch(Exception ex)
                {
                    throw new InvalidOperationException($"EFT • {path} • {ex.Message}",ex);
                }
                if(setupError!=null)throw new InvalidOperationException(Language.Pick("Не удалось подготовить сцену.", "Could not prepare scene."),setupError);
                if(scenes.Count!=before+1 || !scenes[before].isLoaded)throw new InvalidDataException(Language.Pick("EFT не загрузила ", "EFT failed to load ")+path);
            }
            if(stopping)return;
            foreach(var terrain in terrains)ShowGround(terrain);
            if(world.RaidView) world.SetRaidEnvironment(environment,labLights);
            if(geometry.Count==0 && terrains.Count==0)throw new InvalidDataException(Language.Pick("В локации не найдены модели.", "No models found on this map."));
            Progress=Language.Pick("Загрузка бойцов", "Loading characters");
            Plugin.Log.LogInfo($"Загружена локация EFT • {ReplayLog.Map(info.Map)} • сцен {scenes.Count}, объектов {geometry.Count}, ландшафтов {terrains.Count}, света {lights.Count} • {timer.Elapsed.TotalSeconds:0.00} с");
        }
        void ShowGround(Terrain terrain)
        {
            if(!terrain || !terrain.terrainData)return;
            Plugin.Log.Game.LogInfo($"Рельеф • {terrain.name} • активен {terrain.gameObject.activeInHierarchy}, включён {terrain.enabled}, поверхность {terrain.drawHeightmap}, материал {terrain.materialTemplate}");
            // Scene isolation disables the live terrain visibility controllers.
            terrain.gameObject.layer=layer;
            // Its Awake is blocked with the other scene scripts, so apply the ground textures by hand.
            var splat=terrain.GetComponent<JBooth.MicroSplat.MicroSplatTerrain>();
            if(splat)
                try { splat.Sync(); }
                catch(Exception e){Plugin.Log.LogWarning("MicroSplat • "+terrain.name,e);}
            if(!terrain.materialTemplate)
            {
                if(!groundMaterial)
                {
                    var shader=Shader.Find("Nature/Terrain/Standard") ?? Shader.Find("Nature/Terrain/Diffuse");
                    if(shader && shader.isSupported)groundMaterial=new Material(shader);
                }
                if(groundMaterial)terrain.materialTemplate=groundMaterial;
                else Plugin.Log.LogWarning("Нет стандартного шейдера рельефа");
            }
            if(!terrain.gameObject.activeSelf)terrain.gameObject.SetActive(true);
            terrain.enabled=true;
            terrain.drawHeightmap=true;
            terrain.editorRenderFlags |= TerrainRenderFlags.Heightmap;
            terrain.Flush();
        }
        // Interchange ships with whole zones hidden until a player enters a trigger.
        // Restore only the visual defaults before collecting lights and tactical meshes.
        // ForceEnable would also start gameplay components and activate GameObjects.
        void ShowMall(Scene scene)
        {
            var zones=new Il2CppSystem.Collections.Generic.List<DisablerCullingObject>();
            int meshes=0,lods=0,lamps=0;
            foreach(var root in roots)
            {
                if(!root)continue;
                root.GetComponentsInChildren(true,zones);
                foreach(var zone in zones)
                {
                    if(!zone || zone._componentsToTurnOffDefaultState==null)continue;
                    foreach(var state in zone._componentsToTurnOffDefaultState)
                    {
                        if(state==null || !state.isEnabled)continue;
                        var c=state.component;
                        if(!c || c.gameObject.scene!=scene)continue;
                        if(c.TryCast<MeshRenderer>() is { } mesh && !mesh.enabled){mesh.enabled=true;meshes++;}
                        else if(c.TryCast<LODGroup>() is { } lod && !lod.enabled){lod.enabled=true;lods++;}
                        else if(c.TryCast<Light>() is { } light && !light.enabled){light.enabled=true;lamps++;}
                    }
                }
            }
            if(meshes+lods+lamps>0)
                Plugin.Log.Game.LogInfo($"Развязка • {scene.name} • восстановлено моделей {meshes}, групп LOD {lods}, света {lamps}");
        }
        RenderStackController environment;
        LabLights labLights;
        bool raidEnvironment, lightWarning;
        Action<Scene,LoadSceneMode> onScene;
        void OnScene(Scene scene,LoadSceneMode mode)
        {
            if(mode!=LoadSceneMode.Additive || !SceneIsolation.Claim(scene))return;
            scenes.Add(scene);
            try
            {
                scene.GetRootGameObjects(roots);
                bool cylindersOnly=CylindersOnly(scene.path);
                bool settingsOnly=SceneIsolation.FilmEnvironment(scene.buildIndex);
                bool collectLights=labLights!=null && scene.path.Equals(
                    "Assets/Content/Locations/Laboratory/Laboratory_LIGHT.unity",StringComparison.OrdinalIgnoreCase);
                if(scene.path.StartsWith("Assets/Content/Locations/Shopping_Mall/",StringComparison.OrdinalIgnoreCase))
                    ShowMall(scene);
                foreach(var root in roots)
                {
                    if(!root)continue;
                    // Before Start and the next physics step. The scene keeps its actual
                    // renderers, native meshes, lightmaps, shaders, skins and LODs.
                    root.GetComponentsInChildren(true,behaviours);
                    foreach(var b in behaviours)
                    {
                        if(!b)continue;
                        if(collectLights)labLights.Collect(b);
                        if(settingsOnly && b.TryCast<RenderStackController>() is { } controller)
                            environment=controller;
                        // FeatureSet collects active RenderStack objects from
                        // the scene. Their automatic lifecycle stays gated.
                        if(raidEnvironment && b.TryCast<RenderStackStructure.Core.RenderStackObject>() != null)
                        {
                            if(b.isActiveAndEnabled)
                            {
                                try
                                {
                                    b.TryCast<RenderStackStructure.Features.CustomLights.AreaLight>()?.InitIfNeeded();
                                    b.TryCast<RenderStackStructure.Features.CustomLights.TubeLight>()?.InitIfNeeded();
                                }
                                catch(Exception ex)
                                {
                                    b.enabled=false;
                                    if(!lightWarning)Plugin.Log.LogWarning("Источник света EFT недоступен",ex);
                                    lightWarning=true;
                                }
                            }
                            continue;
                        }
                        if(cylindersOnly)
                        {
                            if(b.TryCast<AudioSource>() is { } source){source.Stop();source.playOnAwake=false;}
                            if(b.enabled)b.enabled=false;
                            continue;
                        }
                        if(!settingsOnly && b.TryCast<EFT.Interactive.Door>() is { } door)
                        {
                            var key=DoorTape.Id(door);
                            if(key!=null)Doors[key]=door.transform;
                        }
                        if(b.TryCast<Light>() is { } light)
                        {
                            light.cullingMask=(1<<layer)|(1<<detail);
                            if(light.enabled) lights.Add(light);
                        }
                        else if(b.TryCast<Terrain>() is { } t)
                        {
                            t.gameObject.layer=layer;
                            if (hitCenter.HasValue)
                            {
                                t.treeDistance=hitRange;
                                t.detailObjectDistance=hitRange;
                            }
                            terrains.Add(t);
                            terrainErrors.Add(t.heightmapPixelError);
                            terrainDetails.Add(t.drawTreesAndFoliage);
                        }
                        else if(b.TryCast<MonoBehaviour>() != null || b.TryCast<Camera>() != null || b.TryCast<AudioListener>() != null || b.TryCast<AudioSource>() != null ||
                                b.TryCast<Animator>() != null || b.TryCast<Animation>() != null || b.TryCast<UnityEngine.AI.NavMeshAgent>() != null)
                        {
                            if(b.TryCast<AudioSource>() is { } a){a.Stop();a.playOnAwake=false;}
                            if(b.enabled)b.enabled=false;
                        }
                    }
                    root.GetComponentsInChildren(true,bodies);
                    foreach(var body in bodies) if(body){body.detectCollisions=false;body.isKinematic=true;}
                    root.GetComponentsInChildren(true,colliders);
                    foreach(var c in colliders)if(c && c.enabled)
                    {
                        if(!cylindersOnly) Sight?.Remember(c);
                        c.enabled=false;
                    }
                    root.GetComponentsInChildren(true,renderers);
                    foreach(var r in renderers)
                    {
                        if(!r)continue;
                        if(settingsOnly) { r.enabled=false; continue; }
                        if(cylindersOnly)
                        {
                            if(Cylinders.Add(r))r.gameObject.layer=layer;
                            else r.enabled=false;
                            continue;
                        }
                        var bounds = r.bounds;
                        bool small=r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<TrailRenderer>() != null || r.TryCast<LineRenderer>() != null ||
                            bounds.size.sqrMagnitude<2.25f || r.gameObject.layer==foliage;
                        r.gameObject.layer=small ? detail : layer;
                        if (hitCenter.HasValue && r.enabled && r.gameObject.activeInHierarchy)
                            localMeshes.Add((r,default,default,true));
                        if(!small && r.enabled && r.gameObject.activeInHierarchy)geometry.Add(r);
                    }
                }
            }
            catch(Exception e)
            {
                setupError=e;
                foreach(var root in scene.GetRootGameObjects()) if(root)root.SetActive(false);
            }
            finally{roots.Clear();behaviours.Clear();colliders.Clear();bodies.Clear();renderers.Clear();}
        }
        public void SetTactical(bool value)
        {
            if(value==tactical || stopping)return;
            tactical=value;
            if(!matte)
            {
                var shader=Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Unlit/Color");
                matte=new Material(shader){color=new Color(.32f,.38f,.4f)};
                if(matte.HasProperty("_Glossiness"))matte.SetFloat("_Glossiness",0);
            }
            for(int i=0;i<geometry.Count;i++)
            {
                var renderer=geometry[i];
                if(value)
                {
                    var previous=renderer ? renderer.sharedMaterials : null;
                    oldMaterials.Add(previous);
                    if(previous==null || previous.Length==0)continue;
                    int count=previous.Length;
                    if(!plain.TryGetValue(count,out var mats))
                    {
                        mats=new Material[count];
                        for(int j=0;j<count;j++)mats[j]=matte;
                        plain.Add(count,mats);
                    }
                    // A solid override turns decals, window panes and light
                    // volumes into walls. Keep their original transparency.
                    var replacement=mats;
                    for(int j=0;j<count;j++)
                    {
                        var m=previous[j];
                        if(m && m.renderQueue<2450 && m.shader &&
                           m.shader.name.IndexOf("decal",StringComparison.OrdinalIgnoreCase)<0)continue;
                        if(replacement==mats)replacement=(Material[])mats.Clone();
                        replacement[j]=m;
                    }
                    renderer.sharedMaterials=replacement;
                }
                else if(renderer && i<oldMaterials.Count && oldMaterials[i]!=null)renderer.sharedMaterials=oldMaterials[i];
            }
            if(!value)oldMaterials.Clear();
            for(int j=0;j<terrains.Count;j++)
            {
                var terrain=terrains[j];
                if(!terrain)continue;
                terrain.drawTreesAndFoliage=!value && terrainDetails[j];
                terrain.heightmapPixelError=value ? 65 : terrainErrors[j];
            }
            foreach(var light in lights) if(light)light.enabled=!value;
        }
        public Task Unload()
        {
            stopping=true;
            return closing ?? (closing=Close());
        }
        async Task Close()
        {
            Progress=Language.Pick("Выгрузка локации", "Unloading map");
            try
            {
                if(opening!=null)try{await opening;}catch(Exception ex){Plugin.Log.LogWarning("Загрузка прервана", ex);}
                if(onScene!=null){ SceneManager.sceneLoaded-=onScene; onScene=null; }
                for(int n=scenes.Count-1;n>=0;n--)
                {
                    var s=scenes[n];
                    if(!s.IsValid() || !s.isLoaded)continue;
                    Progress=Language.Pick("Выгрузка сцен EFT   ", "Unloading EFT scenes   ")+(scenes.Count-n)+" / "+scenes.Count;
                    try
                    {
                        // Only unload the exact scene handle acquired by this viewer.
                        var op=SceneManager.UnloadSceneAsync(s);
                        if(op!=null)while(!op.isDone)await GameThread.NextFrame();
                    }
                    catch(Exception ex){Plugin.Log.LogError("Unload scene "+n, ex);}
                }
            }
            finally
            {
                if(isolated)
                {
                    SceneIsolation.End();
                    isolated=false;
                    Plugin.Log.LogInfo($"Завершена выгрузка • сцен {scenes.Count}");
                }
                scenes.Clear(); lights.Clear(); terrains.Clear();geometry.Clear();oldMaterials.Clear();plain.Clear();
                environment=null;
                labLights=null;
                terrainErrors.Clear();terrainDetails.Clear();
                Doors.Clear();
                omitted.Clear();
                localMeshes.Clear();
                Obstacles.Clear();
                Sight?.Clear();
                Sight=null;
                boundsReady=false;
                hitCenter=null;
                Cylinders.Clear();
                if(matte)Object.Destroy(matte);
                if(groundMaterial)Object.Destroy(groundMaterial);
                groundMaterial=null;
                matte=null;
                release?.Invoke();release=null;
                opening=null;
                Progress="";
            }
        }
        public void Dispose(){if(opening!=null)_=Unload();}
    }
}

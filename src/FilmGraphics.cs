using System;
using Comfort.Common;
using EFT.CameraControl;
using EFT.Settings;
using EFT.Settings.PostFx;
using RenderStackStructure.ImageEffects.GradingPostFxStructure;
using RenderStackStructure.Core;
using RenderStackStructure.Data;
using RenderStackStructure.PbrSkyStructure;
using RenderStackStructure.Volumes;
using UnityEngine;
using CameraType = RenderStackStructure.Data.CameraType;

namespace RaidReplay
{
    internal sealed partial class WorldGraphics
    {
        public bool RaidView { get; private set; }
        public RenderTexture Frame => target;
        RenderStackController environment;
        RenderStack stack;
        RenderStackVolumeSystem volumes;
        CameraType fps;
        CameraManagerRs settings;
        PostFxSettingsController postFx;
        RenderStackStructure.Core.CameraRenderer renderer;
        FilmLighting lighting;
        LabLights labLights;
        float replayTime, nextSettings;
        bool settingsWarning;
        int? appliedSettings;

        public void SetReplayTime(float time) => replayTime = time;
        public void LoadRaidLighting(string directory)
        {
            RaidView = true;
            // These lamps belong to the hit, item and tactical viewers.
            key.enabled = fill.enabled = false;
            try { lighting = FilmLighting.Load(directory); }
            catch (Exception e) { Plugin.Log.LogWarning("Не удалось прочитать освещение рейда",e); }
        }

        public void SetRaidEnvironment(RenderStackController controller,LabLights lights)
        {
            if (!controller || !controller.Profile)
                throw new InvalidOperationException(Language.Pick("В сцене нет профиля рендера EFT.",
                    "The map has no EFT rendering profile."));
            environment = controller;
            labLights = lights;
            Plugin.Log.Note($"RaidReplay | EFT profile={controller.Profile.name} scene={controller.gameObject.scene.buildIndex} samples={lighting?.Count ?? 0}");
        }

        // Instantiate the same profile the level's RenderStackController owns.
        // Leave the menu's global RenderStackInstance and player camera alone.
        void OpenRaidRenderer(int width,int height)
        {
            CloseRaidRenderer();
            key.enabled = fill.enabled = false;
            var data = RenderStackDataContainer.Instance;
            fps = data ? data.FpsCamera : null;
            if (!fps && environment.Profile._outputSettings != null)
                foreach (var pair in environment.Profile._outputSettings)
                    if (pair?.CameraType && pair.CameraType.name.Contains("fps",StringComparison.OrdinalIgnoreCase))
                    {
                        fps=pair.CameraType;
                        break;
                    }
            if (!fps) throw new InvalidOperationException("RaidReplay • EFT FPS camera type");
            target = new RenderTexture(width,height,24,RenderTextureFormat.ARGB32) { name="RaidReplay • EFT" };
            if (!target.Create()) throw new InvalidOperationException("RaidReplay • RenderTexture");
            float fov = Camera.fieldOfView;
            Camera.targetTexture = target;
            Camera.aspect = (float)width/height;
            Camera.cullingMask = Mask;
            Camera.allowHDR = true;
            Camera.renderingPath = RenderingPath.DeferredShading;
            volumes = new RenderStackVolumeSystem(Camera.transform);
            stack = new RenderStack(environment.Profile,volumes);
            if (volumes.Stack == null) volumes.Attach(stack);
            foreach (var feature in stack._features._features)
            {
                var sky = feature?.TryCast<ISky>();
                if (sky != null && environment._sun) sky.ProvideSun(environment._sun);
            }
            var output = new RenderToTexturePresenter(Camera,target);
            var info = new CameraInfo(Camera,fps,output.Cast<IPresenter>());
            stack.RegisterCamera(info);
            stack.FlushObjects();
            labLights?.Bind(stack);
            renderer = stack.FindRenderer(fps);
            if (renderer == null || !GameThread.Same(renderer.Camera,Camera))
                throw new InvalidOperationException("RaidReplay • EFT FPS renderer");
            Camera.fieldOfView = fov;
            Camera.aspect = (float)width/height;
            Camera.cullingMask = Mask;
            settings = new CameraManagerRs {
                _renderStack = stack, _actualSettings = environment._levelSettings,
                _Camera_k__BackingField = Camera
            };
            nextSettings = 0;
            appliedSettings = null;
            Plugin.Log.Note($"RaidReplay | EFT RenderStack camera={fps.name} features={stack._features._features.Count} output={width}x{height}");
        }

        void SyncRaidSettings()
        {
            if (Time.unscaledTime < nextSettings) return;
            nextSettings = Time.unscaledTime + 1;
            var manager = Singleton<SettingsManager>.Instantiated ? Singleton<SettingsManager>.Instance : null;
            var g = manager?.Graphics?.Settings;
            if (g == null) return;
            void Set(Action apply)
            {
                try { apply(); }
                catch (Exception error)
                {
                    if (!settingsWarning) Plugin.Log.LogWarning("Настройка камеры EFT недоступна",error);
                    settingsWarning=true;
                }
            }
            if (postFx == null && manager.PostFx?.Settings is { } fx)
                Set(()=>
                {
                    var grade = stack.GetImageEffect(fps,typeof(GradingPostFx))?.TryCast<GradingPostFx>();
                    if (grade == null) return;
                    var adapter = new EmptyPostFx { _gradingPostFx=grade };
                    if (!GameThread.Same(adapter.Effect,grade)) return;
                    postFx = new PostFxSettingsController(adapter.Cast<IGradingPostFx>());
                    postFx.BindTo(fx,false);
                    postFx.TryForceUpdate();
                });
            // Do not reinitialise temporal effects every second while the
            // frame sequence is being written.
            int signature = HashCode.Combine(g.OverallVisibility.Value,g.AntiAliasing.Value,
                g.SSR.Value,g.Ssao.Value,g.Sharpen.Value,g.Noise.Value,g.ChromaticAberrations.Value,g.ZBlur.Value);
            if (appliedSettings == signature) return;
            appliedSettings = signature;
            Set(()=>settings.SetOverallVisibility(g.OverallVisibility.Value));
            Set(()=>settings.SetAntiAliasing(g.AntiAliasing.Value));
            Set(()=>settings.SetSSR(g.SSR.Value));
            Set(()=>settings.SetSSAO(g.Ssao.Value));
            Set(()=>settings.SetSharpen(g.Sharpen.Value));
            Set(()=>settings.SetNoise(g.Noise.Value));
            Set(()=>settings.SetChromaticAberration(g.ChromaticAberrations.Value));
            Set(()=>settings.SetZBlur(g.ZBlur.Value));
        }

        public void RenderRaid(int width,int height,int vision=0)
        {
            FinishLines();
            if (!environment) throw new InvalidOperationException("RaidReplay • EFT RenderStackController");
            var previous = RenderTexture.active;
            try
            {
                if (!target || !target.IsCreated() || target.width!=width || target.height!=height || renderer==null)
                    OpenRaidRenderer(width,height);
                SyncRaidSettings();
                if (renderer.Fov is { } fov && fov.Baseline != Camera.fieldOfView)
                    fov.Baseline = Camera.fieldOfView;
                volumes.Update();
                labLights?.Illuminate(Camera.transform.position);
                stack.EarlyUpdate();
                stack.LateUpdate();
                // Only replay measured parameters on the scene's own sun.
                // Legacy projects use the unmodified map and sky profile.
                if (environment._sun && lighting?.At(replayTime) is {SunOn:true} s)
                {
                    environment._sun.transform.rotation = s.Rotation;
                    environment._sun.color = s.Sun;
                    environment._sun.intensity = s.Strength;
                    environment._sun.shadowStrength = s.Shadow;
                    environment._sun.shadows = s.Shadows;
                }
                optics.Set(vision);
                if (vision==0) Camera.Render();
                else RenderCamera(vision,false);
            }
            finally { RenderTexture.active=previous; }
        }

        void CloseRaidRenderer()
        {
            optics.Set(0);
            try { postFx?.Dispose(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Закрытие PostFX EFT",ex); }
            postFx = null;
            settings = null;
            renderer = null;
            labLights?.Bind(null);
            var oldStack = stack;
            var oldVolumes = volumes;
            stack = null;
            volumes = null;
            try { oldStack?.Dispose(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Закрытие RenderStack EFT",ex); }
            try { if (oldVolumes != null && !oldVolumes._disposed) oldVolumes.Dispose(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Закрытие зон рендера EFT",ex); }
            ClearTarget();
        }

        public void ReleaseRaidRenderer()
        {
            if (!RaidView) return;
            CloseRaidRenderer();
            environment = null;
            labLights = null;
            RaidView = false;
        }
    }
}

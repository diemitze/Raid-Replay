using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    // One isolated preview of the recorded visual, never the active player's profile.
    internal sealed class ArchivePortrait : IDisposable
    {
        internal const int Layer = 7;
        GameObject stage;
        Camera camera;
        Preview model;
        RenderTexture target;
        float nextRender;
        public bool Failed { get; private set; }
        public bool Loaded => model != null;
        public RenderTexture Image => target;
        public Sprite Badge { get; private set; }

        public void Show(RaidInfo raid, string directory)
        {
            Failed = false;
            try
            {
                var actor = raid.Actors[raid.LocalActor];
                if (actor.Side == "BEAR" || actor.Side == "USEC")
                {
                    var windows = Resources.FindObjectsOfTypeAll<EFT.UI.InventoryPlayerModelWithStatsWindow>();
                    if (windows.Length > 0)
                        Badge = actor.Side == "BEAR" ? windows[0]._bearSprite : windows[0]._usecSprite;
                }
                int id;
                using (var tape = new TapeReader(directory))
                {
                    tape.Seek(0, out var first, out _, out _);
                    id = first.Poses.Find(p => p.Actor == raid.LocalActor)?.ModelId ?? -1;
                }
                if (id < 0) { Failed = true; return; }
                stage = new GameObject("RaidReplay • Портрет");
                stage.transform.position = new Vector3(0, -500, 0);
                using (var index = new ModelIndex(directory))
                    model = new Preview(index, id, stage.transform, Layer, false, true);
            }
            catch (Exception ex) { Fail(ex); }
        }

        static T Child<T>(GameObject stage, string name) where T : Component
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(stage.transform, false);
            return obj.AddComponent<T>();
        }

        static void Lamp(GameObject stage, Vector3 rotation, float intensity, Color color)
        {
            var lamp = Child<Light>(stage, "Свет");
            lamp.type = LightType.Directional;
            lamp.cullingMask = 1 << Layer;
            lamp.transform.localRotation = Quaternion.Euler(rotation);
            lamp.intensity = intensity;
            lamp.color = color;
        }

        internal static Camera CreateCamera(GameObject stage, RenderTexture target)
        {
            var camera = Child<Camera>(stage, "Камера");
            camera.enabled = false;
            camera.cullingMask = 1 << Layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.useOcclusionCulling = false;
            camera.allowHDR = false;
            camera.renderingPath = RenderingPath.Forward;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 9;
            camera.fieldOfView = 24;
            camera.transform.localPosition = new Vector3(0, .93f, -4.8f);
            camera.targetTexture = target;
            Lamp(stage, new Vector3(38, 32, 0), 1.16f, new Color(1,.96f,.9f));
            Lamp(stage, new Vector3(17, -129, 0), .76f, new Color(.73f,.84f,1));
            return camera;
        }

        public void Update()
        {
            if (model == null || model.IsLoading) return;
            if (model.Failed) { Dispose(); Failed = true; return; }
            try
            {
                model.PortraitFrame();
                if (Time.unscaledTime < nextRender) return;
                if (!camera)
                {
                    if (!target) target = new RenderTexture(640, 960, 24, RenderTextureFormat.ARGB32);
                    camera = CreateCamera(stage, target);
                }
                try
                {
                    model.AlignPortrait();
                    camera.Render();
                }
                finally { model.RestorePortrait(); }
                nextRender = Time.unscaledTime + 1f/30;
            }
            catch (Exception ex) { Fail(ex); }
        }

        void Fail(Exception ex)
        {
            Dispose();
            Failed = true;
            Plugin.Log.LogWarning("Портрет бойца", ex);
        }

        // Keep only the last good frame for the return swipe. The hit scene
        // uses the same layer and must not inherit the portrait's lights.
        public void Freeze()
        {
            model?.Dispose();
            model = null;
            if (camera) camera.targetTexture = null;
            if (stage) { stage.SetActive(false); Object.Destroy(stage); }
            camera = null;
            stage = null;
            nextRender = 0;
        }

        public void Dispose()
        {
            Freeze();
            if (target) { target.Release(); Object.Destroy(target); }
            target = null;
            Badge = null;
        }
    }
}

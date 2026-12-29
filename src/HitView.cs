using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using static RaidReplay.Language;

namespace RaidReplay
{
    internal sealed class HitView : IDisposable
    {
        ReplayMap map;
        WorldGraphics world;
        HitPath path;
        ModelIndex models;
        TapeReader tape;
        DoorTape doors;
        Task loading, closing;
        readonly Dictionary<Camera,int> masks = new();
        Preview victim, attacker;
        Pose pose, other;
        HitFog fog;
        Vector3 center;
        float radius, yaw, pitch, zoom, refreshAt;
        int width, height;
        bool dirty, rendered, changed;
        RaidInfo raid;
        string directory;
        HitRecord selected;
        public bool Failed { get; private set; }
        public bool Closing => closing != null && !closing.IsCompleted;
        public bool Busy => map?.Busy == true || Closing;
        public bool Ready => rendered;
        public string Status => Failed ? Pick("Не удалось открыть сцену", "Could not open scene") :
            loading != null || Closing ? map?.Progress : Pick("Загрузка бойцов…", "Loading characters…");
        public Vector3? Point { get; private set; }
        public Vector3? Direction { get; private set; }
        public readonly Vector3?[] Anchors = new Vector3?[HitRecord.Parts];

        public void Show(string folder, RaidInfo info, HitRecord hit)
        {
            directory = folder;
            raid = info;
            selected = hit;
            rendered = Failed = false;
            changed = true;
        }

        void Prepare()
        {
            changed = false;
            if (world == null)
            {
                world = new WorldGraphics();
                foreach (var cam in Camera.allCameras)
                {
                    if (cam == world.Camera || (cam.cullingMask & world.Mask) == 0) continue;
                    masks[cam] = cam.cullingMask;
                    cam.cullingMask &= ~world.Mask;
                }
                models = new ModelIndex(directory);
                tape = new TapeReader(directory);
                map = new ReplayMap();
            }
            tape.Seek(selected.Time, out var before, out var after, out float fraction);
            Pose Recorded(int index)
            {
                if (index < 0 || index >= raid.Actors.Count) return null;
                var frame = fraction < .5f ? before : after;
                if (Math.Abs(frame.Time-selected.Time) > .25f) return null;
                return frame.Poses.Find(p => p.Actor == index && p.Alive && p.ModelId >= 0 && p.BonePositions?.Length >= 29);
            }
            pose = selected.Pose ?? Recorded(selected.Victim);
            if (pose == null) throw new InvalidOperationException("Нет позы персонажа");
            int shooter = HitTape.ShooterIndex(raid, selected);
            other = shooter == pose.Actor ? null : Recorded(shooter);
            fog = HitFog.Between(pose.Position, other?.Position);
            ConfigureCamera();
            if (loading == null && map.Busy && !map.Covers(center, fog.Range))
            {
                closing = map.Unload();
                doors = null;
                changed = true;
                return;
            }
            if (!map.Busy) loading = map.Load(raid, world, center, fog.Range);
            Bind(ref victim, pose);
            Bind(ref attacker, other);
            path ??= new HitPath(world);
            path.Set(Point, Direction, other, fog.Range);
            refreshAt = 0;
            if (loading == null) ApplyScene();
        }

        void Bind(ref Preview model, Pose source)
        {
            if (model != null && source?.ModelId == model.Id && !model.Failed) return;
            model?.Dispose();
            model = source == null ? null : new Preview(models, source.ModelId, world.Root.transform, world.Layer,
                inspect: false, hitView: true);
        }

        void ConfigureCamera()
        {
            var bones = pose.BonePositions;
            bool Valid(int i) => (bones[i] - pose.Position).sqrMagnitude is > .000001f and < 16;
            if (!Valid(6)) throw new InvalidOperationException("Нет положения головы");
            var bounds = new Bounds(bones[6], Vector3.zero);
            for (int i=0; i<Rig.Weapon; i++) if (Valid(i)) bounds.Encapsulate(bones[i]);
            Vector3? Between(int a, int b) => Valid(a) && Valid(b) ? (bones[a]+bones[b])*.5f : null;
            Anchors[0] = bones[6];
            Anchors[1] = Between(3,4);
            Anchors[2] = Between(1,2);
            Anchors[3] = Between(8,9);
            Anchors[4] = Between(19,20);
            Anchors[5] = Between(13,15);
            Anchors[6] = Between(24,26);
            Point = selected.Point is Vector3 point && (point-pose.Position).sqrMagnitude<16 ? point : null;
            Direction = selected.Direction is Vector3 d && d.sqrMagnitude is > .99f and < 1.01f ? d : null;
            if (Point.HasValue) Anchors[selected.Part] = Point;
            center = bounds.center + Vector3.up*.055f;
            radius = Mathf.Max(.48f, Mathf.Max(bounds.extents.y+.14f,
                Mathf.Max(bounds.extents.x, bounds.extents.z)*.85f));
            Reset();
        }

        public void Reset()
        {
            if (pose == null) return;
            var forward = Direction ?? (pose.Rotation * Vector3.back);
            yaw = Mathf.Atan2(forward.x, forward.z)*Mathf.Rad2Deg + (Direction.HasValue ? 52 : 20);
            pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y,-1,1))*Mathf.Rad2Deg, -20, 32);
            zoom = 1;
            dirty = true;
        }

        public void Orbit(Vector2 drag)
        {
            yaw += drag.x*.38f;
            pitch = Mathf.Clamp(pitch+drag.y*.38f, -85, 85);
            dirty = true;
        }

        public void Zoom(float delta)
        {
            zoom = Mathf.Clamp(zoom*Mathf.Exp(-delta*.095f), .38f, 5);
            dirty = true;
        }

        void ApplyScene()
        {
            map.Focus(center, fog.Range);
            doors?.Apply(selected.Time);
            map.Cylinders.Apply(selected.Time);
        }

        public void Update()
        {
            if (selected == null || Closing || Failed) return;
            try
            {
                if (loading != null)
                {
                    if (!loading.IsCompleted) return;
                    loading.GetAwaiter().GetResult();
                    loading = null;
                    try { doors = DoorTape.Load(directory, map.Doors); }
                    catch (Exception ex) { Plugin.Log.LogWarning("Двери в разборе", ex); }
                    if (map.Cylinders.Count > 0)
                        map.Cylinders.Match(new Library(System.IO.Path.GetDirectoryName(directory), null).Shots(raid));
                    if (!changed) ApplyScene();
                }
                if (changed) Prepare();
                if (Closing || loading != null || victim.IsLoading || attacker?.IsLoading == true) return;
                if (victim.Failed) throw new InvalidOperationException("Модель недоступна");
                if (!dirty && Time.unscaledTime < refreshAt && width == Screen.width && height == Screen.height) return;
                if (!map.Intact) throw new InvalidOperationException("Локация выгружена");
                victim.Place(pose, pose, 0, false);
                if (attacker?.Ready == true) attacker.Place(other, other, 0, false);
                var rotation = Quaternion.Euler(pitch, yaw, 0);
                var focus = Vector3.Lerp(center, Point ?? center, 1-1/(zoom*zoom));
                var camera = world.Camera;
                camera.fieldOfView = 42;
                float distance = Mathf.Clamp(radius*3.1f/zoom, .45f, HitFog.MaxZoomDistance);
                camera.transform.SetPositionAndRotation(focus-rotation*Vector3.forward*distance, rotation);
                var (start,end) = fog.At(distance);
                world.RenderHit(start,end);
                width = Screen.width;
                height = Screen.height;
                if (!rendered) refreshAt = Time.unscaledTime+.15f;
                else if (Time.unscaledTime >= refreshAt) refreshAt = float.PositiveInfinity;
                rendered = true;
                dirty = false;
            }
            catch (Exception ex)
            {
                Dispose();
                Failed = true;
                Plugin.Log.LogWarning("3D-разбор попадания", ex);
            }
        }

        public void Draw(int x, SwipeBlur blur)
        {
            if (!rendered || Event.current.type != EventType.Repaint) return;
            GUI.BeginGroup(new Rect(x, 0, Screen.width, Screen.height));
            try { world.Draw(0, blur); }
            finally { GUI.EndGroup(); }
        }

        public Vector2 Project(Vector3 point, Rect image)
        {
            var p = world.Camera.WorldToViewportPoint(point);
            return new Vector2(image.x + p.x*image.width, image.yMax - p.y*image.height);
        }

        public void Dispose()
        {
            if (map?.Busy == true) closing = map.Unload();
            victim?.Dispose();
            attacker?.Dispose();
            path?.Dispose();
            models?.Dispose();
            tape?.Dispose();
            foreach (var kv in masks)
                if (kv.Key) kv.Key.cullingMask |= kv.Value & world.Mask;
            masks.Clear();
            world?.Dispose();
            victim = attacker = null;
            tape = null;
            models = null;
            path = null;
            map = null;
            world = null;
            loading = null;
            doors = null;
            raid = null;
            directory = null;
            pose = other = null;
            selected = null;
            Point = Direction = null;
            changed = dirty = rendered = Failed = false;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using static RaidReplay.ReplayUI;
using static RaidReplay.Language;

namespace RaidReplay
{
    internal sealed partial class ArchiveUI
    {
        readonly List<(int part, Vector2 point)> markers = new(HitRecord.Parts);

        void HitModel(Rect r, Rect area, HitRecord hit)
        {
            Label(r.center.x-200, 55, 400, 40, Value(selected.Actors[hit.Victim].Name), 24, White, true, TextAnchor.MiddleCenter);
            if (!hitView.Ready)
            {
                Label(area.x, area.center.y-24, area.width, 48, hitView.Status ?? Pick("Загрузка…", "Loading…"),
                    20, Muted, false, TextAnchor.MiddleCenter);
                return;
            }
            float bottom = r.yMax-57;
            var controls = new Rect(r.center.x-276, bottom, 552, 40);
            Fill(controls, new Color32(4,8,11,166));
            Label(controls.x+9, bottom, 398, 40,
                Pick("ЛКМ  ·  вращение       Колесо  ·  масштаб", "Drag to rotate       /       Scroll to zoom"),
                16, White, false, TextAnchor.MiddleCenter);
            if (Button(new Rect(controls.xMax-139, bottom+2, 137, 36), Glyph.None, Pick("Сбросить", "Reset view")))
                hitView.Reset();

            var ev = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (Hot(area) && ev.type == EventType.ScrollWheel)
            {
                hitView.Zoom(ev.delta.y);
                ev.Use();
            }
            if (Hot(area) && ev.type == EventType.MouseDown && ev.button == 0)
            {
                GUIUtility.hotControl = id;
                ev.Use();
            }
            if (GUIUtility.hotControl == id)
            {
                if (interactive && ev.type == EventType.MouseDrag)
                {
                    hitView.Orbit(ev.delta / Scale);
                    ev.Use();
                }
                if (ev.type == EventType.MouseUp)
                {
                    GUIUtility.hotControl = 0;
                    ev.Use();
                }
            }

            if (ev.type != EventType.Repaint) return;
            if (hit.Loss != null)
            {
                DamageLabels(area, r, hit, true);
                DamageLabels(area, r, hit, false);
            }
            if (hitView.Point is not Vector3 point)
            {
                Label(area.x, area.yMax-32, area.width, 30, Pick("Точка попадания не записана", "Impact point unavailable"),
                    16, Gold, false, TextAnchor.MiddleCenter);
                return;
            }
            var end = hitView.Project(point, r);
            if (!area.Contains(end)) return;
            Circle(end, 25, Ink, 5);
            Circle(end, 22, Gold, 2);
            Circle(end, 12, Ink);
            Circle(end, 8, Red);
        }

        // Keep labels outside the body and in vertical order as the camera turns.
        void DamageLabels(Rect area, Rect square, HitRecord hit, bool left)
        {
            markers.Clear();
            for (int i = 0; i < HitRecord.Parts; i++)
            {
                if (hit.Loss[i] <= 0 || hitView.Anchors[i] is not Vector3 anchor) continue;
                var point = hitView.Project(anchor, square);
                if (area.Contains(point) && (point.x < area.center.x) == left) markers.Add((i, point));
            }
            markers.Sort((a, b) => a.point.y.CompareTo(b.point.y));
            const float width = 116, gap = 55;
            float min = area.y + gap/2;
            for (int j = 0; j < markers.Count; j++)
            {
                var (part, point) = markers[j];
                var tint = part == hit.Part ? Gold : new Color32(238,132,91,255);
                float max = area.yMax - (markers.Count-j-.5f)*gap;
                float y = Mathf.Clamp(point.y, min, max);
                min = y + gap;
                float x = left ? Mathf.Clamp(point.x-248, area.x, area.center.x-width)
                    : Mathf.Clamp(point.x+132, area.center.x, area.xMax-width);
                var edge = new Vector2(left ? x+width : x, y);
                var elbow = edge + new Vector2(left ? 42 : -42, 0);
                Stroke(point, elbow, 1.25f, Muted);
                Stroke(elbow, edge, 1.25f, Muted);
                Circle(point, 7, tint);
                Fill(new Rect(x, y-24, width, 48), new Color32(3,8,11,157));
                Fill(new Rect(left ? x+width-2 : x, y-24, 2, 48), tint);
                Label(x, y-22, width, 21, PartName(part), 15, White, false, TextAnchor.MiddleCenter);
                Label(x, y-2, width, 23, LossText(hit.Loss[part]), 17, tint, true, TextAnchor.MiddleCenter);
            }
        }

        static void Stroke(Vector2 start, Vector2 end, float width, Color tint)
        {
            var delta = end - start;
            if (delta.sqrMagnitude < 1) return;
            var saved = GUI.matrix;
            try
            {
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x)*Mathf.Rad2Deg, start*Scale);
                Fill(new Rect(start.x, start.y-width/2, delta.magnitude, width), tint);
            }
            finally { GUI.matrix = saved; }
        }

        static void Circle(Vector2 center, float size, Color tint, float border = 0)
        {
            GUI.DrawTexture(Pixels(new Rect(center.x-size/2, center.y-size/2, size, size)), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, tint, border*Scale, size*Scale/2);
        }
    }
}

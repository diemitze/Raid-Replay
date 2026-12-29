using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    // Cells in the embedded Lucide sheet, left to right, top to bottom.
    internal enum Glyph
    {
        None = -1, Play, Pause, Camera, Layers, Eye, Keys, Archive, Close,
        Person, People, Skull, Mouse, Sound, Silent, Back, Next,
        Plus, Minus, Delete, Diamond, Map, Alert, Down, Aperture, Star
    }

    internal enum Surface { Panel, Header, Card, Hot, Active, Solid, Tag, Bubble, Modal, Danger }

    internal static class ReplayUI
    {
        public static readonly Color32 Ink = new Color32(16, 20, 23, 255);
        public static readonly Color32 White = new Color32(226, 225, 214, 255);
        public static readonly Color32 Muted = new Color32(164, 179, 184, 255);
        public static readonly Color32 Sand = new Color32(184, 177, 152, 255);
        public static readonly Color32 Gold = new Color32(233, 196, 103, 255);
        public static readonly Color32 Red = new Color32(242, 108, 72, 255);
        public static readonly Color32 Line = new Color32(185, 202, 206, 54);
        static Texture2D icons, background, tab, activeTab, matte, light, stripe, shade, booth, star, softLeft, softRight;
        static Font fallback;
        static GUIStyle style;
        static readonly GUIContent caption = new GUIContent();
        internal static SwipeBlur PageBlur;
        internal static float PageX;
        static bool OffScreen(Rect pixels) => PageBlur.Count > 1 &&
            (PageX + pixels.xMax < -PageBlur.Radius || PageX + pixels.xMin > Screen.width + PageBlur.Radius);
        public static int ScalePercent = 100;
        public static float Scale => Mathf.Max(.1f, Mathf.Min(Screen.width / 1800f, Screen.height / 970f) * (ScalePercent * .01f));
        public static Rect Pixels(Rect r)
        {
            float s = Scale;
            return Rect.MinMaxRect(Mathf.Round(r.x * s), Mathf.Round(r.y * s),
                Mathf.Round(r.xMax * s), Mathf.Round(r.yMax * s));
        }
        public static string Clock(float seconds)
        {
            int t = Math.Max(0, (int)seconds);
            return (t >= 3600 ? (t / 3600).ToString("00") + ":" : "") +
                (t / 60 % 60).ToString("00") + ":" + (t % 60).ToString("00");
        }

        static Texture2D Texture(string name, int width, int height) =>
            new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "RaidReplay." + name, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
            };

        static Texture2D Pattern(string name, int w, int h, Func<float, float, Color> sample)
        {
            var texture = Texture(name, w, h);
            var pixels = new Color32[w*h];
            for (int j = 0; j < h; ++j)
                for (int i = 0; i < w; ++i)
                    pixels[j*w+i] = sample((float)i/(w-1), 1f-(float)j/(h-1));
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        public static Texture2D Background => background ? background :
            (background = Pattern("Menu", 96, 64, (x, y) => {
                float blue = Mathf.Pow(1-y, 5) * Mathf.Clamp01(1-3.8f*(x-.44f)*(x-.44f));
                return Color.Lerp(new Color32(4, 6, 7, 255), new Color32(35, 67, 76, 255), blue)
                    + new Color(.07f,.06f,.045f,0)*x*y;
            }));
        public static Texture2D Booth => booth ? booth :
            (booth = Pattern("Profile", 96, 64, (x, y) => {
                float blue = Mathf.Pow(1-y, 7) * (1-x*.65f);
                float band = Mathf.Exp(-120*(x-.26f)*(x-.26f)) * Mathf.Sin(y*Mathf.PI);
                return Color.Lerp(new Color32(2, 4, 5, 255), new Color32(28, 37, 55, 255), blue)
                    + new Color(.12f,.12f,.11f,0)*band;
            }));
        public static Texture2D Shade => shade ? shade :
            (shade = Pattern("Banner", 32, 32, (x, y) => new Color(.01f,.02f,.025f,1f-(1-y*.82f)*Mathf.Sqrt(x))));

        public static void Stripes(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!stripe)
            {
                stripe = Pattern("Stripes", 16, 16, (x,y) => new Color(1,1,1, (15*(x-y+2))%16 < 5 ? .028f : 0));
                stripe.wrapMode = TextureWrapMode.Repeat;
            }
            GUI.DrawTextureWithTexCoords(Pixels(r), stripe, new Rect(0,0,r.width/16,r.height/16));
        }

        static Texture2D TabFace(bool active) => Pattern("Tab", 232, 32, (x,y) => {
            Color c = active
                ? Color.Lerp(new Color32(248,251,253,255),new Color32(163,176,186,255),y)
                : Color.Lerp(new Color32(42,59,70,255),new Color32(14,28,35,255),y);
            c.a = Mathf.Clamp01(232*(.885f+.115f*y-x));
            return c;
        });
        public static void Tab(Rect r, Glyph glyph, string title, bool active, bool hot, bool enabled)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!tab) tab = TabFace(false);
            if (!activeTab) activeTab = TabFace(true);
            Picture(r, active ? activeTab : tab, enabled ? Color.white : Color.gray);
            Color tint = active ? Ink : hot ? White : Muted;
            Icon(glyph, r.x+21, r.center.y, 20, tint);
            Label(r.x+52, r.y, r.width-75, r.height, title, 17, tint, active);
        }

        public static void Release()
        {
            foreach (var t in new[] { icons, background, tab, activeTab, matte, light, stripe, shade, booth, star, softLeft, softRight })
                if (t) Object.Destroy(t);
            if (fallback) Object.Destroy(fallback);
            style = null;
        }

        public static void Picture(Rect rect, Texture image, Color tint, bool crop = false)
        {
            if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
            GUI.DrawTexture(Pixels(rect), image, crop ? ScaleMode.ScaleAndCrop : ScaleMode.StretchToFill,
                true, 0, tint, 0, 0);
        }

        // Blend existing page images only. No screen readback or camera capture.
        public static void MovingPicture(Rect rect, Texture image, ScaleMode mode)
        {
            if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
            var area = Pixels(rect);
            if (OffScreen(area)) return;
            GUI.DrawTexture(area, image, mode, true, 0, Color.white, 0, 0);
            BlurImage(area, image, mode, PageBlur);
        }

        internal static void BlurImage(Rect area, Texture image, ScaleMode mode, SwipeBlur blur)
        {
            float x = area.x;
            for (int i = 1; i < blur.Count; i++)
            {
                area.x = x + SwipeBlur.Shift(i);
                GUI.DrawTexture(area, image, mode, true, 0, new Color(1, 1, 1, blur.OverlayAlpha(i)), 0, 0);
            }
        }

        public static void Fill(Rect rect, Color tint)
        {
            if (PageBlur.Count == 1 || rect.height < 6)
            {
                Picture(rect, Texture2D.whiteTexture, tint);
                return;
            }
            if (Event.current.type != EventType.Repaint || rect.width <= 0) return;
            var area = Pixels(rect);
            if (OffScreen(area)) return;
            float radius = Mathf.Min(Mathf.Round(PageBlur.Radius), Mathf.Floor(area.width / 2));
            if (radius < 1)
            {
                GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, tint, 0, 0);
                return;
            }
            // Integrate the triangle filter at each vertical edge, leaving the
            // uniform interior single-pass even for a full-width panel.
            if (!softLeft || !softRight)
            {
                static Color Ramp(float u) => new Color(1,1,1, u < .5f ? 2*u*u : 1-2*(1-u)*(1-u));
                softLeft = Pattern("SwipeLeft", 32, 2, (u, v) => Ramp(u));
                softRight = Pattern("SwipeRight", 32, 2, (u, v) => Ramp(1-u));
            }
            var edge = new Rect(area.x - radius, area.y, 2 * radius, area.height);
            GUI.DrawTexture(edge, softLeft, ScaleMode.StretchToFill, true, 0, tint, 0, 0);
            edge.x = area.xMax - radius;
            GUI.DrawTexture(edge, softRight, ScaleMode.StretchToFill, true, 0, tint, 0, 0);
            area.x += radius;
            area.width -= 2 * radius;
            if (area.width > 0) GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, tint, 0, 0);
        }
        public static void Frame(Rect rect, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.DrawTexture(Pixels(rect), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, tint,
                Mathf.Max(1, Scale), 0);
        }

        public static void Box(Rect r, Surface surface = Surface.Panel, float opacity = 1)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!matte) matte = Pattern("Matte", 2, 16, (x,y) =>
                Color.Lerp(new Color32(40,46,48,249), new Color32(14,17,18,249), y));
            if (!light) light = Pattern("Paper", 2, 16, (x,y) =>
                Color.Lerp(new Color32(252,250,231,255), new Color32(186,182,161,255), y));
            Color edge = Line;
            switch (surface)
            {
                case Surface.Header: Picture(r, matte, new Color(.78f,1,1,.95f)); break;
                case Surface.Card: Picture(r, matte, Color.white); break;
                case Surface.Active: Fill(r, Sand); break;
                case Surface.Solid: Picture(r, light, Color.white); break;
                case Surface.Hot: Fill(r, new Color32(60,70,73,253)); edge = Muted; break;
                case Surface.Modal: Fill(r, new Color32(12,15,16,255)); break;
                case Surface.Danger: Fill(r, new Color32(117,48,32,255)); edge = Red; break;
                case Surface.Tag: Fill(r, new Color32(5,7,8,212)); return;
                case Surface.Bubble:
                    Fill(r, new Color(.025f,.03f,.035f,.88f*opacity));
                    edge = new Color(.75f,.69f,.5f,.5f*opacity);
                    break;
                default: Fill(r, new Color32(6,8,9,231)); break;
            }
            Frame(r, edge);
        }

        public static void Icon(Glyph glyph, float x, float centerY, float size, Color tint)
        {
            if (glyph == Glyph.None || Event.current.type != EventType.Repaint) return;
            if (glyph == Glyph.Star)
            {
                if (!star) star = Pattern("Star", 64, 64, (u,v) => {
                    float x=u-.5f, y=.54f-v;
                    float angle=Mathf.Abs(Mathf.Repeat(Mathf.Atan2(x,y)+Mathf.PI/5,2*Mathf.PI/5)-Mathf.PI/5);
                    float edge=Mathf.Sqrt(x*x+y*y)*(Mathf.Cos(angle)+2.25f*Mathf.Sin(angle));
                    return new Color(1,1,1,Mathf.Clamp01((.515f-edge)*32));
                });
                DrawSprite(Pixels(new Rect(x, centerY-size/2, size, size)), star, new Rect(0,0,1,1), tint);
                return;
            }
            if (!icons)
            {
                using (var stream = typeof(ReplayUI).Assembly.GetManifestResourceStream("RaidReplay.Controls.png"))
                using (var reader = new BinaryReader(stream))
                {
                    icons = Texture("Controls", 2, 2);
                    ImageConversion.LoadImage(icons, reader.ReadBytes((int)stream.Length), true);
                }
            }
            int i = (int)glyph;
            DrawSprite(Pixels(new Rect(x, centerY - size / 2, size, size)), icons,
                new Rect(i % 8 / 8f, (2 - i / 8) / 3f, 1 / 8f, 1 / 3f), tint);
        }

        internal static void DrawSprite(Rect area, Texture image, Rect uv, Color tint)
        {
            if (OffScreen(area)) return;
            var old = GUI.color;
            float x = area.x, alpha = tint.a;
            try
            {
                for (int i = 0; i < PageBlur.Count; i++)
                {
                    area.x = x + SwipeBlur.Shift(i);
                    tint.a = alpha * PageBlur.GlyphAlpha(i);
                    GUI.color = tint;
                    GUI.DrawTextureWithTexCoords(area, image, uv);
                }
            }
            finally { GUI.color = old; }
        }

        static void Format(int size, bool bold, bool wrap = false)
        {
            if (style == null || !style.font)
            {
                Font face = Array.Find<Font>(Resources.FindObjectsOfTypeAll<Font>(), f => f && f.dynamic &&
                    (f.name == "Bender" || f.name == "Bender-Regular") && f.HasCharacter('Я'));
                if (!face && !fallback)
                    fallback = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Arial" }, 18);
                style = new GUIStyle(GUIStyle.none) { font = face ? face : fallback ? fallback : GUI.skin.font,
                    richText = false, clipping = TextClipping.Clip };
            }
            style.fontSize = Mathf.Max(9, Mathf.RoundToInt(size * Scale));
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            style.wordWrap = wrap;
        }
        public static float Width(string text, int size, bool bold = false)
        {
            Format(size, bold);
            caption.text = text;
            return style.CalcSize(caption).x / Scale;
        }
        public static void Label(float x, float y, float w, float h, string text, int size, Color color,
            bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, bool wrap = false)
        {
            if (Event.current.type != EventType.Repaint || w <= 0 || string.IsNullOrEmpty(text)) return;
            var area = Pixels(new Rect(x, y, w, h));
            if (OffScreen(area)) return;
            Format(size, bold, wrap);
            style.alignment = align;
            float left = area.x, alpha = color.a;
            var normal = style.normal;
            caption.text = text;
            for (int i = 0; i < PageBlur.Count; i++)
            {
                area.x = left + SwipeBlur.Shift(i);
                if (i == 0 || (i & 1) != 0)
                {
                    color.a = alpha * PageBlur.GlyphAlpha(i);
                    normal.textColor = color;
                }
                GUI.Label(area, caption, style);
            }
        }

        public static void Control(Rect r, Glyph glyph, string title, bool hot, Surface normal = Surface.Card,
            int size = 18, bool enabled = true, bool bold = false, string key = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            var surface = hot && enabled ? (normal == Surface.Card ? Surface.Hot :
                normal == Surface.Active ? Surface.Solid : normal) : normal;
            var tint = !enabled ? new Color32(130,142,146,204) :
                surface == Surface.Active || surface == Surface.Solid ? Ink : White;
            Box(r, surface);
            if (hot && enabled) Frame(r, White);
            float icon = glyph == Glyph.None ? 0 : 20;
            float gap = icon > 0 && !string.IsNullOrEmpty(title) ? 9 : 0;
            float keyWidth = key == null ? 0 : Width(key, 15) + 13;
            float span = icon + gap + (key == null ? 0 : 13 + keyWidth);
            float space = r.width - span - 10;
            while (size > 12 && Width(title, size, bold) > space) size--;
            float width = string.IsNullOrEmpty(title) ? 0 : Math.Min(space, Width(title, size, bold));
            float start = r.center.x - (span + width) / 2;
            Icon(glyph, start, r.center.y, icon, tint);
            Label(start + icon + gap, r.y, width + 3, r.height, title, size, tint, bold);
            if (key == null) return;
            var badge = new Rect(r.xMax-(start-r.x)-keyWidth, r.center.y-11, keyWidth, 22);
            Frame(badge, new Color(tint.r/255f,tint.g/255f,tint.b/255f,.32f));
            Label(badge.x, badge.y, keyWidth, 22, key, 15, tint, false, TextAnchor.MiddleCenter);
        }
    }
}

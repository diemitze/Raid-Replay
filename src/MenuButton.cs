using System;
using EFT.InputSystem;
using EFT.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    internal sealed class MenuButton : IDisposable
    {
        readonly Action show;
        DefaultUIButton play;
        RectTransform anchor;
        Texture2D cameraIcon;
        GameObject shield;
        static bool blocked;

        internal MenuButton(Action show) { this.show = show; }
        internal Texture2D Icon => cameraIcon;
        internal Transform ArchiveCanvas => shield ? shield.transform : null;
        public void SetBackground(bool visible)
        {
            if (shield)
                shield.transform.GetChild(0).GetComponent<RawImage>().color =
                    visible ? Color.white : Color.clear;
        }

        public void Update()
        {
            var menu = CommonUI.Exist(out var ui) && ui ? ui.MenuScreen : null;
            var target = menu && menu.isActiveAndEnabled ? menu._playButton : null;
            if (!target || !target.isActiveAndEnabled || !target.Interactable ||
                !menu._playerButton || !menu._playerButton.isActiveAndEnabled || shield)
            {
                if (anchor && anchor.gameObject.activeSelf) anchor.gameObject.SetActive(false);
                return;
            }
            if (target != play || !anchor)
            {
                if (anchor) Object.Destroy(anchor.gameObject);
                play = target;
                CreateButton();
            }
            // Text bounds account for translation, font size and the user's UI scale.
            var label = play._headerLabel;
            var bounds = label ? label.textBounds : default;
            if (label && bounds.size.x > 1f && bounds.size.y > 1f)
            {
                Place(label.rectTransform, bounds.max.x, bounds.center.y, bounds.size.y);
            }
            else
            {
                var button = play.transform.Cast<RectTransform>();
                Place(button, button.rect.xMax, button.rect.center.y, button.rect.height * .6f);
            }
            if (!anchor.gameObject.activeSelf) anchor.gameObject.SetActive(true);
        }

        void Place(RectTransform from, float right, float center, float height)
        {
            var parent = anchor.parent;
            var unit = parent.InverseTransformVector(from.TransformVector(Vector3.up * height)).magnitude;
            float size = Mathf.Clamp(unit * 1.5f, 38, 64);
            var point = parent.InverseTransformPoint(from.TransformPoint(new Vector3(right, center, 0)));
            anchor.sizeDelta = new Vector2(size, size);
            anchor.localPosition = point + Vector3.right * (size * .93f);
        }

        void CreateButton()
        {
            if (!cameraIcon) cameraIcon = DrawIcon();
            var obj = new GameObject("RaidReplay • Архив", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>(), Il2CppInterop.Runtime.Il2CppType.Of<LayoutElement>(),
                Il2CppInterop.Runtime.Il2CppType.Of<RawImage>(), Il2CppInterop.Runtime.Il2CppType.Of<Button>());
            obj.layer = play.gameObject.layer;
            obj.GetComponent<LayoutElement>().ignoreLayout = true;
            anchor = obj.transform.Cast<RectTransform>();
            anchor.SetParent(play.transform.parent, false);
            var image = obj.GetComponent<RawImage>();
            image.texture = cameraIcon;
            var button = obj.GetComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.normalColor = ReplayUI.White;
            colors.highlightedColor = ReplayUI.Sand;
            colors.pressedColor = Color.white;
            colors.fadeDuration = .08f;
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                if (play && play.isActiveAndEnabled && play.Interactable && !shield) show();
            });
        }

        // Two reels, a rounded body and the lens. Transparent pixels remain transparent
        // on all menu backgrounds, including events with an animated backdrop.
        static Texture2D DrawIcon()
        {
            const int n = 160;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                name = "RaidReplay.Camera", wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[n * n];
            for (int j = 0; j < n; ++j)
            for (int i = 0; i < n; ++i)
            {
                float x = (i + .5f) * 40 / n, y = (j + .5f) * 40 / n;
                float reel = Mathf.Sqrt(Mathf.Pow(Mathf.Abs(x - 15) - 5.4f, 2) + Mathf.Pow(y - 29, 2));
                float body = new Vector2(Mathf.Max(0, Mathf.Abs(x - 15) - 7.6f),
                                         Mathf.Max(0, Mathf.Abs(y - 15) - 5.2f)).magnitude;
                bool lens = x >= 27.8f && x < 36.3f && Mathf.Abs(y - 15) < .57f * (x - 23);
                bool ink = body <= 3 || (reel <= 4.65f && reel >= 2.15f) || lens;
                pixels[j * n + i] = new Color32(255, 255, 255, (byte)(ink ? 255 : 0));
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        internal static void Install(HarmonyLib.Harmony hooks)
        {
            hooks.Patch(HarmonyLib.AccessTools.Method(typeof(InputNodeAbstract), "TranslateInput"),
                prefix: new HarmonyLib.HarmonyMethod(typeof(MenuButton), nameof(FilterInput)));
            hooks.Patch(HarmonyLib.AccessTools.Method(typeof(MenuScreen), "TranslateCommand"),
                prefix: new HarmonyLib.HarmonyMethod(typeof(MenuButton), nameof(FilterCommand)));
        }

        static bool FilterInput(Il2CppSystem.Collections.Generic.List<ECommand> __0, ref Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> __1)
        {
            if (!blocked) return true;
            __0?.Clear();
            __1 = null;
            return false;
        }

        static bool FilterCommand(ref InputNode.ETranslateResult __result)
        {
            if (!blocked) return true;
            __result = InputNode.ETranslateResult.BlockAll;
            return false;
        }
        public void BlockMenu()
        {
            if (shield) return;
            try
            {
                shield = new GameObject("RaidReplay • Ввод", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>(), Il2CppInterop.Runtime.Il2CppType.Of<Canvas>(),
                                        Il2CppInterop.Runtime.Il2CppType.Of<GraphicRaycaster>());
                shield.layer = 5; // Unity UI
                Object.DontDestroyOnLoad(shield);
                var canvas = shield.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                var fill = new GameObject("Pointer shield", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>(), Il2CppInterop.Runtime.Il2CppType.Of<RawImage>());
                fill.layer = shield.layer;
                var rt = fill.transform.Cast<RectTransform>();
                rt.SetParent(shield.transform, false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                var image = fill.GetComponent<RawImage>();
                image.texture = ReplayUI.Background;
                image.color = Color.white;
                image.raycastTarget = true;
                image.canvasRenderer.cullTransparentMesh = false;
                blocked = true;
                if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
                if (anchor) anchor.gameObject.SetActive(false);
            }
            catch
            {
                UnblockMenu();
                throw;
            }
        }

        public void UnblockMenu()
        {
            blocked = false;
            if (shield) {
                shield.SetActive(false);
                Object.Destroy(shield);
            }
            shield = null;

        }

        public void Dispose()
        {
            UnblockMenu();
            if (anchor) Object.Destroy(anchor.gameObject);
            if (cameraIcon) Object.Destroy(cameraIcon);
        }
    }
}

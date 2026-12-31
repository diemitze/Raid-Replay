using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using EFT.Settings.Game;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    internal sealed class CharacterPanel : IDisposable
    {
        Transform canvas;
        EquipmentTab equipmentTab;
        RectTransform right;
        ContainersPanel containers;
        ScrollRect scroll;
        InventoryController controller;
        ArchiveItemContext context;
        SkillManager skills;
        SimpleContextMenu menu;
        ArchiveItemContext menuContext;
        Rect bounds;
        public bool Ready => equipmentTab && right;

        public void Hide()
        {
            // Keep the initialized native item views, without invoking EFT's
            // disable/close handlers or leaving any item on screen.
            if (!Ready) return;
            pressed = null;
            if (scroll) scroll.StopMovement();
            Place(new Rect(-2400, 0, 1190, 702));
        }
        readonly Il2CppSystem.Collections.Generic.List<ItemView> views = new();
        readonly List<Popup> windows = new List<Popup>();

        sealed class Popup
        {
            public UIInputNode View;
            public ArchiveItemContext Context;
        }

        public static void Install(Harmony hooks)
        {
            var target=AccessTools.Method(typeof(ItemUiContext),nameof(ItemUiContext.InitSpecificationPanel));
            if(target.IsDefined(typeof(Il2CppInterop.Common.Attributes.SharedBodyAttribute),false)) throw new InvalidOperationException(target.Name);
            hooks.Patch(target,
                prefix: new HarmonyMethod(typeof(CharacterPanel), nameof(ShowSpecification)));
            ArchiveItemContext.Install(hooks);
        }

        // InfoWindow.Show ignores its controller argument when populating the specification.
        // Never feed the live player's equipment, stash or controller to an archive inspector.
        static bool ShowSpecification(ItemUiContext __instance, ItemSpecificationPanel __0, ItemContext __1,
            ContextInteractions<EItemInfoButton> __2)
        {
            if (!ArchiveItemContext.Lookup(__1,out var archive)) return true;
            var panel = archive.Panel;
            var equipment = panel.context.Item.Cast<InventoryEquipment>();
            if (__0._wishlistIcon)
            {
                __0._wishlistIcon.gameObject.SetActive(false);
                __0._wishlistIcon = null; // Skip wishlist subscriptions on this clone only.
            }
            __0.Show(archive.Native, new Il2CppSystem.Collections.Generic.List<MongoID>(), panel.controller, new CompoundItem[] { equipment },
                panel.skills, __instance.WeaponPreviewPool, __instance, __2, __instance.Tooltip, equipment, null);
            return false;
        }

        static void SetRect(RectTransform t, float x, float y, float width, float height, float scale)
        {
            t.anchorMin = t.anchorMax = t.pivot = Vector2.up;
            t.anchoredPosition = new Vector2(x, -y);
            t.sizeDelta = new Vector2(width, height);
            t.localScale = new Vector3(scale, scale, 1);
        }

        // ItemView.OnClick can bypass ContextInteractions for Ctrl/Shift quick moves.
        // Route only clicks on visible archive items, never native item input or slot headers.
        static void BlockItemInput(Transform target)
        {
            var group = target.GetComponent<CanvasGroup>() ?? target.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            foreach (var child in target.GetComponentsInChildren<CanvasGroup>(true))
                child.ignoreParentGroups = false;
        }

        public void Show(Transform parent, RaidInfo raid, string directory)
        {
            if (!CommonUI.Exist(out var ui) || !ui.InventoryScreen || !ItemUiContext.Instance)
                throw new InvalidOperationException(Language.Pick("Интерфейс инвентаря ещё загружается.", "Inventory UI is still loading."));
            canvas = parent;
            var source = ui.InventoryScreen._itemsPanel;
            var equipment = ReplayEquipment.Load(raid, directory);
            controller = ReplayEquipment.Controller(equipment, raid.Actors[raid.LocalActor]);
            context = new ArchiveItemContext(this, equipment);
            skills = new SkillManager();

            // Presets, tabs, stash, vitals, hotbar and navigation are siblings or ancestors.
            // Clone only the two branches, including the container mask and its scrollbars.
            var group = source._containers.transform.parent.parent;
            if (group.GetComponentInChildren<ContainersPanel>(true) != source._containers ||
                group.GetComponentInChildren<ItemsPanel>(true))
                throw new InvalidOperationException(Language.Pick("Изменилась структура панели контейнеров.", "Container panel structure has changed."));
            equipmentTab = Object.Instantiate(source._equipmentPanel, canvas, false);
            var fit = equipmentTab.GetComponent<ContentSizeFitter>();
            if (fit) fit.enabled = false;
            right = Object.Instantiate(group.gameObject, canvas, false).transform.Cast<RectTransform>();
            containers = right.GetComponentInChildren<ContainersPanel>(true);
            scroll = containers.GetComponent<ScrollRect>();
            right.gameObject.SetActive(true);
            equipmentTab.gameObject.SetActive(true);
            Place(new Rect(0, 0, 1190, 702));
            // The final argument disables the header's live equip picker in both panels.
            equipmentTab.Show(context.Native, equipment, controller, skills, null, true);
            containers.Show(context.Native, equipment, controller, skills, null, true);
            BlockItemInput(equipmentTab.transform);
            BlockItemInput(right);
            LayoutRebuilder.ForceRebuildLayoutImmediate(right);
            if (scroll) scroll.verticalNormalizedPosition = 1;
        }

        public void Place(Rect area)
        {
            if (!equipmentTab) return;
            var next = new Rect(area.x, Screen.height - area.yMax, area.width, area.height);
            if (next == bounds) return;
            bounds = next;
            float scale = Mathf.Min(area.width / 1190f, area.height / 702f);
            float x = area.center.x - 595 * scale, y = area.center.y - 351 * scale;
            SetRect(equipmentTab.RectTransform, x + 51 * scale, y + 24 * scale, 494, 650, scale);
            SetRect(right, x + 592 * scale, y + 10 * scale, 590, 682, scale);
        }

        Item pressed;
        Item pendingMenu;
        Item pendingItem;
        EItemInfoButton pendingAction;
        Vector2 down;

        public void InputEvent(Event ev, Vector2 origin)
        {
            var point = origin + ev.mousePosition;
            point.y = Screen.height - point.y;
            if (ev.type == EventType.ScrollWheel)
            {
                Scroll(point, ev.delta.y);
                ev.Use();
            }
            else if (ev.type == EventType.MouseDown)
            {
                pressed = ev.button == 0 && ev.clickCount == 2 && ev.modifiers == EventModifiers.None
                    ? Hit(point) : null;

                down = point;
            }
            else if (ev.type == EventType.MouseUp && ev.button == 0)
            {
                var item = pressed;
                pressed = null;
                if (item != null && (down - point).sqrMagnitude <= 36 && GameThread.Same(Hit(point), item))
                {
                    Click(item, point, false);
                    ev.Use();
                }
            }
        }

        public void Scroll(Vector2 point, float delta)
        {
            if (!scroll || Top(point) != null || MenuOpen || !Contains(right, point)) return;
            scroll.OnScroll(new PointerEventData(EventSystem.current)
                { position = point, scrollDelta = Vector2.down * delta });
        }

        static bool Contains(RectTransform t, Vector2 point) =>
            RectTransformUtility.RectangleContainsScreenPoint(t, point, null);

        Popup Top(Vector2? point = null)
        {
            Popup top = null;
            foreach (var window in windows)
            {
                var view = window.View;
                if (!view || !view.isActiveAndEnabled || (point.HasValue && !Contains(view.RectTransform, point.Value))) continue;
                if (top == null || top.View.transform.GetSiblingIndex() < view.transform.GetSiblingIndex()) top = window;
            }
            return top;
        }

        public Item Hit(Vector2 point)
        {
            if (!equipmentTab || MenuOpen || !bounds.Contains(point)) return null;
            var window = Top(point);
            Transform target = window != null ? window.View.transform :
                Contains(right, point) ? right : equipmentTab.transform;
            target.GetComponentsInChildren<ItemView>(false, views);
            for (int i = views.Count - 1; i >= 0; --i)
            {
                var view = views[i];
                if (!view || !view.isActiveAndEnabled || view.Item == null || !Contains(view.RectTransform, point)) continue;
                var mask = view.GetComponentInParent<RectMask2D>();
                if (mask && !Contains(mask.transform.Cast<RectTransform>(), point)) continue;
                if (GameThread.Same(view.Item.Owner, controller)) return view.Item;
            }
            return null;
        }

        bool MenuOpen => menu && menu.gameObject.activeSelf;

        public void Click(Item item, Vector2 point, bool rightClick)
        {
            if (!ArchiveItemContext.Ready || item == null || controller == null || !GameThread.Same(item.Owner, controller)) return;
            CloseMenu();
            if (!rightClick)
            {
                using (var click = new ArchiveItemContext(this, item))
                    Open(item, click.CanOpen ? EItemInfoButton.Open : EItemInfoButton.Inspect);
                return;
            }

            var ui = ItemUiContext.Instance;
            if (!menu) menu = Object.Instantiate(ui.ContextMenu, canvas, false);
            menuContext = new ArchiveItemContext(this, item);
            menu.transform.SetAsLastSibling();
            menu.Show(point, menuContext.Actions(), null, item);
            Fit(menu.RectTransform);
        }

        // Keep native windows over the transparent character area of the IMGUI archive.
        void Fit(RectTransform rect)
        {
            var size = rect.rect.size;
            if (size.x <= 0 || size.y <= 0) return;
            float scale = Mathf.Min(1, Mathf.Min(bounds.width / size.x, bounds.height / size.y));
            rect.localScale = new Vector3(scale, scale, 1);
            var pos = rect.position;
            pos.x = Mathf.Clamp(pos.x, bounds.xMin - rect.rect.xMin * scale, bounds.xMax - rect.rect.xMax * scale);
            pos.y = Mathf.Clamp(pos.y, bounds.yMin - rect.rect.yMin * scale, bounds.yMax - rect.rect.yMax * scale);
            rect.position = pos;
        }

        internal void SelectAction(Item item,EItemInfoButton action)
        {
            // Finish the native callback before disposing its ItemContext.
            pendingItem=item;
            pendingAction=action;
        }

        internal void Open(Item item, EItemInfoButton action)
        {
            if (controller == null || !GameThread.Same(item.Owner, controller)) return;
            bool grid = action == EItemInfoButton.Open;
            if (!grid && action != EItemInfoButton.Inspect) return;
            foreach (var existing in windows)
            {
                if (!existing.View || !existing.View.isActiveAndEnabled || !GameThread.Same(existing.Context.Item,item) ||
                    (existing.View.TryCast<GridWindow>() != null) != grid) continue;
                existing.View.transform.SetAsLastSibling();
                return;
            }
            var popup = new Popup { Context = new ArchiveItemContext(this, item) };
            windows.Add(popup);
            try
            {
                var ui = ItemUiContext.Instance;
                if (grid)
                {
                    if (!popup.Context.CanOpen) throw new InvalidOperationException(Language.Pick("У предмета нет ячеек.", "This item has no slots."));
                    var window = Object.Instantiate(ui._gridWindowTemplate, canvas, false);
                    popup.View = window;
                    if (window._sortPanel)
                    {
                        window._sortPanel.gameObject.SetActive(false);
                        window._sortPanel = null;
                    }
                    window.Show(item.Cast<CompoundItem>(), popup.Context.Native, controller, ui, GameSettingsGroup.EPriorityWindowMode.Disabled);
                    window._priorityWindowToggle.gameObject.SetActive(false);
                    foreach (var content in window.GetComponentsInChildren<ContainedGridsView>(true))
                        BlockItemInput(content.transform);
                }
                else
                {
                    var window = Object.Instantiate(ui._infoWindowTemplate, canvas, false);
                    popup.View = window;
                    window.Show(popup.Context.Native, controller, null, ui, popup.Context.Actions());
                    BlockItemInput(window._itemSpecificationPanel._modsContainer);
                }
                var rect = popup.View.RectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
                rect.position = bounds.center + new Vector2(18, -18) * ((windows.Count - 1) % 4);
                LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
                Fit(rect);
                if (windows.Count > 8) Close(windows[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Окно предмета в архиве", ex);
                Close(popup);
            }
        }

        public void Update(bool interactive)
        {
            if(pendingItem!=null)
            {
                var item=pendingItem;
                pendingItem=null;
                CloseMenu();
                if(interactive && equipmentTab) Open(item,pendingAction);
            }
            // SimpleContextMenu.Update closes on any mouse-up. Show after that frame.
            if (!interactive || !equipmentTab) pendingMenu = null;
            else if (Input.GetMouseButtonUp(1))
                pendingMenu = Hit(Input.mousePosition);
            else if (pendingMenu != null)
            {
                var item = pendingMenu;
                pendingMenu = null;
                Click(item, Input.mousePosition, true);
            }
            if (menuContext != null && !MenuOpen) CloseMenu();
            for (int i = windows.Count - 1; i >= 0; i--)
            {
                var popup = windows[i];
                if (!popup.View || !popup.View.gameObject.activeSelf) Close(popup);
                else Fit(popup.View.RectTransform);
            }
        }

        public bool Back()
        {
            if (MenuOpen) { CloseMenu(); return true; }
            var popup = Top();
            if (popup == null) return false;
            Close(popup);
            return true;
        }

        void CloseMenu()
        {
            if (MenuOpen) Release(menu.Close);
            menuContext?.Dispose();
            menuContext = null;
        }

        static void Release(Action close)
        {
            try { close(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Закрытие панели", ex); }
        }

        static void Destroy(Component component)
        {
            if (!component) return;
            component.gameObject.SetActive(false);
            Object.Destroy(component.gameObject);
        }

        void Close(Popup popup)
        {
            windows.Remove(popup);
            if (popup.View && popup.View.gameObject.activeSelf) Release(popup.View.Close);
            Destroy(popup.View);
            Release(popup.Context.Dispose);
        }

        public void CloseWindows()
        {
            pendingItem=null;
            pendingMenu=null;
            CloseMenu();
            while (windows.Count > 0) Close(windows[windows.Count - 1]);
        }

        public void Dispose()
        {
            CloseWindows();
            Destroy(menu);
            // UIElement.Close calls UI.Dispose(), including EquipmentTab's registered slots.
            if (equipmentTab) Release(equipmentTab.Close);
            if (containers) Release(containers.Close);
            if (context != null) Release(context.Dispose);
            Destroy(equipmentTab);
            Destroy(right);
            menu = null;
            right = null;
            equipmentTab = null;
            bounds = default;
            containers = null;
            scroll = null;
            controller = null;
            context = null;
            canvas = null;
            skills = null;
            pressed = null;
            pendingMenu = null;
            views.Clear();
        }
    }
}

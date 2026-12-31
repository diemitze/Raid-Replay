using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static RaidReplay.ReplayUI;
using Object = UnityEngine.Object;

namespace RaidReplay
{
    // The native character panel owns a detached copy of the selected recording.
    internal sealed partial class ArchiveUI : IDisposable
    {
        readonly Func<Library> storage;
        Library library;
        readonly Action<RaidInfo, int> play;
        readonly ReplaySettings settings;
        readonly MenuButton menu;
        readonly string versionLabel = $"SPT {Plugin.Log.SptVersion}    |    RAID REPLAY {Plugin.Version}";
        readonly List<RaidInfo> all = new(), favorites = new();
        readonly List<RaidInfo> filtered = new();
        bool clipsOnly;
        string mapFilter;
        List<RaidInfo> raids => filtered;
        static bool IsClip(RaidInfo raid) => raid.Clip || raid.Result == "КЛИП";
        readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>();
        readonly Scroller history = new Scroller(smooth:true), kills = new Scroller();
        RaidInfo selected;
        RaidInfo[] pendingDelete;
        string error;
        int lastFrame;
        float noticeUntil;
        Page page;
        TabTransition tabs;
        ArchiveEscape escape;
        bool interactive, oldestFirst, favoritesOnly, settingsOpen;
        bool ModalOpen => error != null || pendingDelete != null;

        public bool Open { get; private set; }

        public ArchiveUI(Func<Library> storage, Action<RaidInfo, int> play, ReplaySettings settings)
        {
            this.storage = storage;
            this.play = play;
            this.settings = settings;
            menu = new MenuButton(Show);
        }

        void Show()
        {
            if (Open) return;
            Plugin.Log.Note($"Archive | {Screen.width}x{Screen.height} lang={(Language.Russian ? "ru" : "en")}");
            try { menu.BlockMenu(); }
            catch (Exception ex)
            {
                noticeUntil = Time.realtimeSinceStartup + 6;
                Plugin.Log.LogError("Open archive", ex);
                return;
            }
            Open = true;
            escape.Reset(Input.GetKey(KeyCode.Escape));
            lastFrame = Time.frameCount;
            Try(() =>
            {
                library = storage();
                Reload(0);
                Plugin.Log.Note($"Archive loaded | recordings={all.Count} Hz={settings.Hz.Value}");
            });
        }

        internal void Refresh()
        {
            if (!Open || library == null || pendingDelete != null) return;
            Try(() => Reload(selected == null ? 0 : Math.Max(0, raids.IndexOf(selected))));
        }

        void Reload(int index)
        {
            all.Clear();
            favorites.Clear();
            var keepPage = page;
            Select(null);
            all.AddRange(library.All());
            archiveBytes = null;
            if (settingsOpen) MeasureArchive();
            if (oldestFirst) all.Reverse();
            RebuildFavorites();
            page = keepPage;
            Select(raids.Count == 0 ? null : raids[Mathf.Clamp(index, 0, raids.Count - 1)]);
        }

        void RebuildFavorites()
        {
            favorites.Clear();
            foreach (var raid in all) if (raid.Favorite) favorites.Add(raid);
            RebuildList();
        }

        void RebuildList()
        {
            // The last recording of a map may have just been deleted.
            if (mapFilter != null && !all.Exists(r => Location(r) == mapFilter)) mapFilter = null;
            filtered.Clear();
            foreach (var raid in favoritesOnly ? favorites : all)
                if ((!clipsOnly || IsClip(raid)) && (mapFilter == null || Location(raid) == mapFilter)) filtered.Add(raid);
        }

        void Filter(bool onlyStars, bool onlyClips = false)
        {
            if (favoritesOnly == onlyStars && clipsOnly == onlyClips) return;
            favoritesOnly = onlyStars;
            clipsOnly = onlyClips;
            Refilter();
        }

        void CycleMap()
        {
            var maps = new List<string>();
            foreach (var raid in all) if (!maps.Contains(Location(raid))) maps.Add(Location(raid));
            maps.Sort(StringComparer.Ordinal);
            int next = maps.IndexOf(mapFilter) + 1;
            mapFilter = next < maps.Count ? maps[next] : null;
            Refilter();
        }

        void Refilter()
        {
            RebuildList();
            history.Offset = 0;
            if (selected == null || !raids.Contains(selected))
                Select(raids.Count == 0 ? null : raids[0]);
        }

        void ToggleFavorite(RaidInfo item)
        {
            int index = raids.IndexOf(item);
            library.SetFavorite(item, !item.Favorite);
            RebuildFavorites();
            if (favoritesOnly && selected == item && !item.Favorite)
                Select(raids.Count == 0 ? null : raids[Math.Min(index, raids.Count - 1)]);
        }

        void Select(RaidInfo item)
        {
            selected = item;
            if (item == null) page = Page.History;
            kills.Offset = 0;
            PrepareCharacter(settingsOpen ? null : item);
        }

        void Try(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                Plugin.Log.LogError("Archive action", ex);
            }
        }

        public void Update()
        {
            if (!Open)
            {
                menu.Update();
                return;
            }
            if (AdvanceTransition())
            {
                lastFrame = Time.frameCount;
                return;
            }
            bool resumed = lastFrame + 1 < Time.frameCount;
            if (resumed) menu.SetBackground(true);
            // Advance once per frame, outside the repeated OnGUI passes.
            if (!tabs.Active && !ModalOpen && !Switching)
            {
                if (VisiblePage == Page.History) history.Advance(Time.unscaledDeltaTime);
                if (VisiblePage == Page.Hits) hitScroll.Advance(Time.unscaledDeltaTime);
            }
            // Freeze previews during a swipe. Never load a scene for a tab
            // that a more recent click has already queued us to leave.
            if (!tabs.Active && !pendingPage.HasValue && pendingWatch == null)
            {
                if (VisiblePage == Page.History) portrait.Update();
                if (VisiblePage == Page.Hits) hitView.Update();
            }
            Try(() => character.Update(VisiblePage == Page.Gear && !tabs.Active && !Switching && !ModalOpen));
            lastFrame = Time.frameCount;
            if (escape.Poll(Input.GetKey(KeyCode.Escape), resumed)) Back();
        }

        public void Close()
        {
            if (!Open) return;
            Open = false;
            CancelTransitions();
            Select(null);
            menu.UnblockMenu();
            pendingDelete = null;
            error = null;
            all.Clear();
            favorites.Clear();
            library = null;
            archiveBytes = null;
            favoritesOnly = clipsOnly = settingsOpen = false;
            mapFilter = null;
            filtered.Clear();
            history.Offset = 0;
            foreach (var texture in images.Values) if (texture) Object.Destroy(texture);
            images.Clear();
        }

        public void Dispose()
        {
            Close();
            menu.Dispose();
        }

        void Back()
        {
            if (Switching) return;
            if (error != null) error = null;
            else if (pendingDelete != null) pendingDelete = null;
            else if (settingsOpen) SettingsTab(false);
            else if (character.Back()) return;
            else if (page != Page.History) SelectPage(Page.History);
            else Close();
        }

        void SettingsTab(bool value) => SwitchTo(value ? Page.Settings : page);

        void SelectPage(Page value)
        {
            if (value == Page.History || selected != null) SwitchTo(value);
        }

        static Rect ArchiveBounds()
        {
            float sw = Screen.width / Scale, sh = Screen.height / Scale;
            float w = Mathf.Min(2050, sw - 52), h = Mathf.Min(1120, sh - 150);
            return new Rect((sw - w) / 2, 63 + (sh - 150 - h) / 2, w, h);
        }

        static Rect CharacterRect(Rect bounds) => new Rect(0, 0, bounds.width - 559, bounds.height);
        static Rect DetailsRect(Rect bounds) => new Rect(bounds.width - 543, 0, 543, bounds.height);

        public void Draw()
        {
            if (!Open)
            {
                if (Time.realtimeSinceStartup < noticeUntil)
                    GUI.Box(new Rect(Screen.width / 2f - 300, 30, 600, 45),
                            Language.Pick("Не удалось открыть архив. См. ", "Could not open archive. See ") + Plugin.Log.Location);
                return;
            }
            var ev = Event.current;
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                ev.Use();
                // Playback may hand control back between Update and this OnGUI.
                // Its Escape must never close the archive or dismiss a second level.
                if (escape.KeyDown(lastFrame == Time.frameCount)) Back();
                return;
            }
            float savedScale = DrawScale;
            int depth = GUI.depth;
            var matrix = GUI.matrix;
            var color = GUI.color;
            var contentColor = GUI.contentColor;
            bool enabled = GUI.enabled;
            try
            {
                DrawScale = Scale;
                GUI.depth = -1000;
                GUI.enabled = true;
                GUI.contentColor = GUI.color = Color.white;
                GUI.matrix = Matrix4x4.identity;
                if (screenFade.Covered) return;
                // The map follows its page, but the tab buttons keep the same hit boxes and IDs.
                if (VisiblePage == Page.Hits) hitView.Draw(slideX);
                else if (tabs.Active && tabs.Previous == Page.Hits) hitView.Draw(PreviousX);
                interactive = !ModalOpen && screenFade.Clear;
                Header(Screen.width / Scale);
                if (!Open) return;
                interactive = !ModalOpen && !tabs.Active && !Switching;
                if (interactive && !settingsOpen && page == Page.History && selected != null && ev.type == EventType.KeyDown &&
                    (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
                {
                    ev.Use();
                    Watch(selected, -1);
                    return;
                }
                if (tabs.Active)
                {
                    if (ev.type == EventType.Repaint)
                    {
                        if (Math.Abs(PreviousX) < slideWidth) DrawPage(tabs.Previous, PreviousX);
                        if (Math.Abs(slideX) < slideWidth) DrawPage(VisiblePage, slideX);
                        if (tabs.SharedDetails) DrawFixedDetails();
                        if (tabs.SharedFooter) Footer(Screen.width / Scale, Screen.height / Scale, VisiblePage);
                    }
                }
                else DrawPage(VisiblePage, 0);
                interactive = true;
                if (ModalOpen)
                {
                    character.CloseWindows();
                    Modal(new Rect(0, 0, Screen.width / Scale, Screen.height / Scale));
                }
            }
            finally
            {
                DrawScale = savedScale;
                DrawScreenFade(ref screenFade);
                GUI.enabled = enabled;
                GUI.depth = depth;
                GUI.matrix = matrix;
                GUI.color = color;
                GUI.contentColor = contentColor;
            }
        }

        void DrawFixedDetails()
        {
            // EFT draws the equipment canvas underneath IMGUI. Cover just its
            // overflow with the matching slice of the menu background.
            var bounds = ArchiveBounds();
            var area = Pixels(bounds);
            float width = Screen.width - slideWidth;
            GUI.DrawTextureWithTexCoords(new Rect(slideWidth, area.y, width, area.height),
                Background, new Rect((float)slideWidth / Screen.width, 1 - area.yMax / Screen.height,
                    width / Screen.width, area.height / Screen.height));
            GUI.BeginGroup(area);
            try { Details(DetailsRect(bounds), selected, VisiblePage); }
            finally { GUI.EndGroup(); }
        }

        void DrawPage(Page shown, int x)
        {
            GUI.BeginGroup(new Rect(x, 0, tabs.Active ? slideWidth : Screen.width, Screen.height));
            float oldX = PageX;
            try
            {
                PageRight = tabs.Active ? slideWidth : 0;
                PageX = x;
                if (!tabs.SharedFooter) Footer(Screen.width / Scale, Screen.height / Scale, shown);
                var bounds = shown == Page.Hits
                    ? new Rect(0, 0, Screen.width / Scale, Screen.height / Scale) : ArchiveBounds();
                var area = Pixels(bounds);
                origin = area.position + Vector2.right * x;
                PageX = origin.x;
                GUI.BeginGroup(area);
                try
                {
                    if (shown == Page.Settings) DrawSettings(new Rect(0, 0, bounds.width, bounds.height));
                    else if (shown == Page.Hits) DrawHits(bounds);
                    else if (shown == Page.Gear) Character(CharacterRect(bounds));
                    else
                    {
                        History(new Rect(0, 0, 595, bounds.height));
                        if (selected == null) Empty(new Rect(611, 0, bounds.width-611, bounds.height));
                        else Profile(new Rect(611, 0, bounds.width-1170, bounds.height));
                    }
                    if (!tabs.SharedDetails && (shown == Page.History || shown == Page.Gear) && selected != null)
                        Details(DetailsRect(bounds), selected, shown);
                }
                finally { GUI.EndGroup(); }
            }
            finally
            {
                PageRight = 0;
                PageX = oldX;
                GUI.EndGroup();
            }
        }

        void Header(float width)
        {
            Fill(new Rect(0, 0, width, 51), new Color32(2, 5, 8, 92));
            Fill(new Rect(0, 50, width, 1.5f), Line);
            Rect TabRect(float index) => new Rect(32 + 234 * index, 10, 232, 31);
            if (!settingsOpen && Event.current.type == EventType.Repaint)
            {
                var marker = TabRect(tabs.Active ? tabs.Marker : (int)page);
                Fill(new Rect(marker.x, 48, marker.width, 2), Gold);
            }
            bool Section(int index, Glyph glyph, string title, bool active)
            {
                var rect = TabRect(index);
                bool enabled = index == 0 || selected != null;
                Tab(rect, glyph, title, active, Hot(rect), enabled);
                return enabled && Clicked(rect);
            }
            if (Section(0, Glyph.Archive, Language.Pick("АРХИВ РЕЙДОВ", "RAID ARCHIVE"), !settingsOpen && page == Page.History)) SelectPage(Page.History);
            if (Section(1, Glyph.Person, Language.Pick("СНАРЯЖЕНИЕ", "GEAR"), !settingsOpen && page == Page.Gear)) SelectPage(Page.Gear);
            if (Section(2, Glyph.Aperture, Language.Pick("ПОПАДАНИЯ 3D", "3D HITS"), !settingsOpen && page == Page.Hits)) SelectPage(Page.Hits);
            var back = new Rect(width - 193, 0, 142, 50);
            var backColor = Hot(back) ? Gold : White;
            Icon(Glyph.Back, back.x + 7, back.center.y, 23, backColor);
            Label(back.x + 30, 0, back.width - 30, 50, Language.Pick("НАЗАД", "BACK"), 26, backColor, false, TextAnchor.MiddleCenter);
            if (Clicked(back)) Back();
            if (page == Page.Hits && !settingsOpen && selected != null)
            {
                Label(978, 0, width-1356, 50, MapName(Location(selected))+"    /    "+Ended(selected),
                    17, Sand, false, TextAnchor.MiddleCenter);
                if (Button(new Rect(width-368, 6, 159, 38), Glyph.Play, Language.Pick("СМОТРЕТЬ","WATCH"), Surface.Solid))
                {
                    Watch(selected, -1);
                }
            }
        }

        void Footer(float width, float height, Page shown)
        {
            if (shown == Page.Hits)
            {
                if (Button(new Rect(width-217, height-57, 193, 40), Glyph.None, Language.Pick("НАСТРОЙКИ","SETTINGS")))
                    SettingsTab(true);
                return;
            }

            float y = height - 75;
            Fill(new Rect(0, y, width, 75), new Color32(25, 27, 28, 132));
            Fill(new Rect(0, y, width, 1.5f), Line);
            Label(32, y, 348, 75, versionLabel, 16, new Color32(128, 141, 145, 255));
            Label(width - 600, y, 325, 75, settings.Record.Value
                ? Language.Pick("Запись  ·  ", "Recording  ·  ") + settings.Hz.Value + Language.Pick(" Гц", " Hz")
                : Language.Pick("Запись выключена", "Recording off"), 17, settings.Record.Value ? Muted : Gold, false, TextAnchor.MiddleRight);
            if (Button(new Rect(width - 249, y+16, 222, 43), Glyph.None, Language.Pick("НАСТРОЙКИ", "SETTINGS"),
                shown == Page.Settings ? Surface.Solid : Surface.Card)) SettingsTab(!settingsOpen);
        }

        void Photo(Rect rect, RaidInfo raid)
        {
            var image = Thumbnail(Location(raid));
            if (image) Picture(rect, image, Color.white, true);
            else
            {
                Fill(rect, Ink);
                Icon(Glyph.Map, rect.center.x - 16, rect.center.y, 32, Sand);
            }
            Frame(rect, Line);
        }

        void History(Rect rect)
        {
            Box(rect);
            Fill(new Rect(1, 1, rect.width-2, 70), new Color32(16, 25, 30, 240));
            if (Button(new Rect(17, 17, 146, 37), Glyph.None, Language.Pick("ВСЕ", "ALL") + "   " + all.Count,
                favoritesOnly || clipsOnly ? Surface.Card : Surface.Solid)) Filter(false);
            if (Button(new Rect(169, 17, 189, 37), Glyph.Star, Language.Pick("ИЗБРАННОЕ", "FAVORITES") + "   " + favorites.Count,
                favoritesOnly ? Surface.Solid : Surface.Card)) Filter(true);
            if (Button(new Rect(364, 17, 117, 37), Glyph.None, Language.Pick("КЛИПЫ", "CLIPS"),
                clipsOnly ? Surface.Solid : Surface.Card)) Filter(false, true);
            var order = new Rect(rect.width - 106, 17, 85, 37);
            Box(order, Hot(order) ? Surface.Hot : Surface.Card);
            Label(order.x, order.y, 85, 37, Language.Pick("Дата", "Date") + (oldestFirst ? " ↑" : " ↓"), 17, Muted, false, TextAnchor.MiddleCenter);
            if (Clicked(order))
            {
                oldestFirst = !oldestFirst;
                all.Reverse();
                favorites.Reverse();
                filtered.Reverse();
                history.Offset = 0;
            }
            var place = new Rect(20, 71, 300, 38);
            Label(28, 71, 290, 38, mapFilter == null ? Language.Pick("Локация: все", "Location: all") : MapName(mapFilter),
                17, Hot(place) ? Gold : Sand);
            if (Clicked(place)) CycleMap();
            Label(398, 71, 105, 38, Language.Pick("Время", "Time"), 17, Sand, false, TextAnchor.MiddleCenter);
            Label(504, 71, 88, 38, Language.Pick("Убийства", "Kills"), 16, Sand, false, TextAnchor.MiddleCenter);
            var area = new Rect(2, 109, rect.width-4, rect.height-112);
            float step = Mathf.Floor(Mathf.Min(122, area.height / 6));
            RaidInfo toggle = null;
            history.Draw(this, area, raids.Count, step, (i, y, w) =>
            {
                var raid = raids[i];
                var row = new Rect(0, y, w, step-3);
                bool active = selected == raid;
                Fill(row, active ? Sand : Hot(row) ? new Color32(48,55,56,255) : new Color32(23,26,27,255));
                if (active) Fill(new Rect(0, y, 4, row.height), Color.white);
                var cell = new Color32(255,255,255,6);
                Fill(new Rect(w-195, y, 104, row.height), cell);
                Fill(new Rect(w-89, y, 89, row.height), cell);
                Photo(new Rect(9, y+7, 144, row.height-14), raid);
                var star = new Rect(12, y+10, 35, 35);
                Box(star, Surface.Tag);
                Icon(Glyph.Star, star.x+6, star.center.y, 23, Hot(star) ? White : raid.Favorite ? Gold : Muted);
                if (Clicked(star)) toggle = raid;
                Label(170, row.center.y-30, w-370, 32, MapName(Location(raid)), 19, active ? Ink : White, true);
                Label(170, row.center.y+3, w-370, 27, Ended(raid), 15, active ? Ink : Muted);
                Label(w-195, y, 104, row.height, Clock(raid.Duration), raid.Duration >= 3600 ? 18 : 22, active ? Ink : Muted, false, TextAnchor.MiddleCenter);
                Label(w-89, y, 89, row.height, raid.Kills.Count.ToString(), 22, active ? Ink : Muted, false, TextAnchor.MiddleCenter);
                if (Clicked(row) && !active) Select(raid);
            });
            // Removing a star can change the number of visible rows.
            if (toggle != null) Try(() => ToggleFavorite(toggle));
        }

        void Empty(Rect r)
        {
            Box(r);
            var center = r.center;
            Icon(Glyph.Camera, center.x - 34, center.y - 60, 68, Sand);
            Label(r.x, center.y - 22, r.width, 40, all.Count > 0 && (clipsOnly || mapFilter != null) ? Language.Pick("Нет подходящих записей", "No matching recordings")
                : favoritesOnly ? Language.Pick("В избранном пока пусто", "No favorites yet")
                : Language.Pick("Пока нет записей", "No recordings yet"), 26, White, true, TextAnchor.MiddleCenter);
            string hint = favoritesOnly ? Language.Pick("Нажмите звезду рядом с рейдом на вкладке «Все рейды».", "Click the star next to a raid in All raids.")
                : settings.Record.Value ? Language.Pick("Здесь появятся завершённые рейды.", "Completed raids will appear here.")
                : Language.Pick("Включите запись новых рейдов в настройках.", "Enable recording in Settings to save new raids.");
            Label(r.x, center.y + 22, r.width, 38, hint, 18, Muted, false, TextAnchor.MiddleCenter);
        }

        void Details(Rect r, RaidInfo raid, Page shown)
        {
            Box(r);
            float x = r.x, y = r.y, w = r.width;
            var banner = new Rect(x+1, y+1, w-2, 184);
            Photo(banner, raid);
            Picture(banner, Shade, Color.white);
            string title = MapName(Location(raid)).ToUpperInvariant();
            int size = 40;
            while (size > 22 && Width(title, size, true) > w-50) size--;
            Label(x+25, y+43, w-50, 64, title, size, Color.white, true);
            Label(x+25, y+105, 290, 40, Ended(raid), 18, White);
            if (Button(new Rect(r.xMax-178, y+115, 156, 44), Glyph.Play, Language.Pick("СМОТРЕТЬ", "WATCH"), Surface.Solid))
            {
                Watch(raid, -1);
                return;
            }

            var summary = new Rect(x+1, y+185, w-2, 92);
            Fill(summary, new Color32(15,18,18,250));
            Stripes(summary);
            void Stat(int column, string value, string caption, Color tint)
            {
                float left = x + w*column/4;
                int font = 21;
                while (font > 12 && Width(value, font, true) > w/4-5) font--;
                Label(left, y+191, w/4, 43, value, font, tint, true, TextAnchor.MiddleCenter, true);
                Label(left, y+232, w/4, 33, caption, 16, Muted, false, TextAnchor.MiddleCenter);
            }
            Stat(0, Language.Saved(raid.Result), Language.Pick("Результат", "Result"), ResultColor(raid));
            Stat(1, Clock(raid.Duration), Language.Pick("Время", "Duration"), White);
            Stat(2, raid.Kills.Count.ToString(), Language.Pick("Убийства", "Kills"), White);
            Stat(3, raid.Hz + Language.Pick(" Гц", " Hz"), Language.Pick("Запись", "Recording"), White);

            KillList(new Rect(x, y+277, w, r.height-352), raid);
            var remove = new Rect(x+12, r.yMax-55, 133, 42);
            Color tint = Hot(remove) ? Red : Sand;
            Icon(Glyph.Delete, remove.x+12, remove.center.y, 20, tint);
            Label(remove.x+43, remove.y, 117, 42, Language.Pick("УДАЛИТЬ", "DELETE"), 18, tint);
            if (Clicked(remove)) pendingDelete = new[] { raid };
            if (Button(new Rect(x+148, r.yMax-54, 185, 41), Glyph.Star, raid.Favorite
                ? Language.Pick("В ИЗБРАННОМ", "FAVORITED") : Language.Pick("В ИЗБРАННОЕ", "FAVORITE"),
                raid.Favorite ? Surface.Solid : Surface.Card)) Try(() => ToggleFavorite(raid));
            if (Button(new Rect(r.xMax-200, r.yMax-54, 186, 41), Glyph.None,
                shown == Page.Gear ? Language.Pick("АРХИВ РЕЙДОВ", "RAID ARCHIVE") : Language.Pick("СНАРЯЖЕНИЕ", "GEAR")))
                SelectPage(page == Page.Gear ? Page.History : Page.Gear);
        }

        void KillList(Rect r, RaidInfo raid)
        {
            Fill(new Rect(r.x, r.y, r.width, 1.5f), Line);
            Icon(Glyph.Skull, r.x+19, r.y+27, 21, White);
            Label(r.x+50, r.y, r.width-110, 53, Language.Pick("ИСТОРИЯ УБИЙСТВ", "KILL HISTORY"), 18, White);
            Label(r.xMax-70, r.y, 52, 53, raid.Kills.Count.ToString(), 18, Sand, false, TextAnchor.MiddleRight);
            if (raid.Kills.Count == 0)
            {
                Label(r.x, r.y+92, r.width, 40, Language.Pick("В этом рейде нет убийств", "No kills in this raid"),
                    17, Muted, false, TextAnchor.MiddleCenter);
                return;
            }
            kills.Draw(this, new Rect(r.x+6, r.y+53, r.width-12, r.height-53), raid.Kills.Count, 69, (i, y, w) =>
            {
                var kill = raid.Kills[i];
                var row = new Rect(0, y, w, 67);
                bool hot = Hot(row);
                Fill(row, hot ? new Color32(47,59,61,255) : new Color32(26,29,29,255));
                Label(9, y, 80, 67, Clock(kill.Time), kill.Time >= 3600 ? 15 : 18, new Color32(155,201,211,255));
                Label(90, y+6, w-310, 29, Value(kill.Name), 19, White);
                string level = kill.Level > 0 ? kill.Level + Language.Pick(" ур.", " lvl") : "—";
                Label(90, y+35, w-310, 23, Value(Language.Saved(kill.Side)) + " · " + level, 16, Muted);
                Label(w-209, y+6, 135, 29, Value(ItemText.Name(kill.WeaponId, kill.Weapon)), 18, White);
                Label(w-209, y+35, 136, 23, Value(Language.Saved(kill.BodyPart)), 16, Muted);
                Label(w-78, y, 70, 67, kill.Distance.ToString("0.#") + Language.Pick(" м", " m"), 16, White, false, TextAnchor.MiddleRight);
                if (hot) Fill(new Rect(0, y, 3, 67), Sand);
                if (Clicked(row)) Watch(raid, i);
            });
        }

        void Modal(Rect screen)
        {
            Fill(screen, new Color32(4, 6, 6, 202));
            float x = screen.center.x - 295, y = screen.center.y - 134;
            Box(new Rect(x, y, 590, 268), Surface.Modal);
            if (error != null)
            {
                Label(x + 30, y + 19, 530, 42, Language.Pick("Не удалось выполнить действие", "Action failed"), 24, Red, true);
                Label(x + 30, y + 73, 530, 112, error, 17, White, false, TextAnchor.UpperLeft, true);
                if (!settingsOpen && Button(new Rect(x + 30, y + 196, 224, 44), Glyph.None, Language.Pick("Настройки", "Settings")))
                {
                    error = null;
                    SettingsTab(true);
                }
                if (Button(new Rect(x + 404, y + 196, 156, 44), Glyph.None, Language.Pick("Понятно", "OK"))) error = null;
            }
            else
            {
                var targets = pendingDelete;
                bool bulk = settingsOpen;
                Label(x + 30, y + 23, 530, 44, bulk ? Language.Pick("Удалить все записи?", "Delete all recordings?")
                    : Language.Pick("Удалить запись?", "Delete recording?"), 27, bulk ? Red : White, true);
                Label(x + 30, y + 78, 530, 35, bulk
                    ? Language.Pick("Записей в этом профиле  ·  ", "Recordings in this profile  ·  ") + targets.Length
                    : MapName(Location(targets[0])) + "     /     " + Ended(targets[0]), 19, Sand, true);
                Label(x + 30, y + 119, 530, 55, bulk
                    ? Language.Pick("Будут удалены и избранные рейды. Отменить удаление нельзя.", "Favorites will also be deleted. This cannot be undone.")
                    : Language.Pick("Восстановить запись после удаления не получится.", "Deleted recordings cannot be recovered."),
                    17, Muted, false, TextAnchor.UpperLeft, true);
                if (Button(new Rect(x + 212, y + 196, 166, 44), Glyph.None, Language.Pick("Отмена    Esc", "Cancel    Esc"))) pendingDelete = null;
                if (Button(new Rect(x + 392, y + 196, 168, 44), Glyph.Delete, bulk
                    ? Language.Pick("Удалить всё", "Delete all") : Language.Pick("Удалить", "Delete"), Surface.Danger))
                {
                    pendingDelete = null;
                    Try(() =>
                    {
                        int index = bulk ? 0 : raids.IndexOf(targets[0]);
                        Plugin.Log.Note($"Archive delete requested | count={targets.Length}");
                        try
                        {
                            foreach (var target in targets) library.Delete(target);
                            Plugin.Log.Note("Archive delete complete");
                        }
                        finally { Reload(index); }
                    });
                }
            }
        }

        bool Hot(Rect r) => interactive && Pixels(r).Contains(Event.current.mousePosition);
        bool Clicked(Rect r) => interactive && GUI.Button(Pixels(r), GUIContent.none, GUIStyle.none);
        bool Button(Rect r, Glyph glyph, string title, Surface surface = Surface.Card)
        {
            Control(r, glyph, title, Hot(r), surface, r.height >= 41 ? 18 : 16, true, surface == Surface.Solid);
            return Clicked(r);
        }

        // Only visible rows are drawn, even in an archive with thousands of raids.
        sealed class Scroller
        {
            readonly SmoothValue motion;
            float offset;
            public Scroller(bool smooth=false)
            {
                if (smooth) motion = new SmoothValue(.05f);
            }
            public float Offset
            {
                get => motion?.Current ?? offset;
                set { offset = value; motion?.Snap(value); }
            }
            public void Advance(float seconds) => motion?.Advance(seconds);
            float grip;
            public void Draw(ArchiveUI ui, Rect r, int count, float step, Action<int, float, float> draw)
            {
                if (count == 0) { Offset = 0; return; }
                if (r.height < 1) return;
                float total = count * step, max = Mathf.Max(0, total - r.height);
                if (motion != null) motion.Limit(max);
                else Offset = Mathf.Clamp(Offset, 0, max);
                int id = GUIUtility.GetControlID(FocusType.Passive);
                if (max > 0)
                {
                    float thumb = Mathf.Max(32, r.height * r.height / total);
                    float track = r.height - thumb;
                    var ev = Event.current;
                    float y = ev.mousePosition.y / Scale - r.y;
                    if (ui.interactive && ev.type == EventType.ScrollWheel && ui.Hot(r))
                    {
                        if (motion != null) motion.Move(ev.delta.y * 28, 0, max);
                        else Offset = Mathf.Clamp(Offset + ev.delta.y * 28, 0, max);
                        ev.Use();
                    }
                    var bar = new Rect(r.xMax - 12, r.y, 12, r.height);
                    if (ui.interactive && ev.type == EventType.MouseDown && ev.button == 0 && ui.Hot(bar))
                    {
                        GUIUtility.hotControl = id;
                        grip = y - track * Offset / max;
                        if (grip < 0 || grip > thumb) grip = thumb / 2;
                    }
                    if (GUIUtility.hotControl == id)
                    {
                        if (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag)
                        {
                            Offset = Mathf.Clamp01((y - grip) / track) * max;
                            ev.Use();
                        }
                        if (ev.type == EventType.MouseUp)
                        {
                            GUIUtility.hotControl = 0;
                            ev.Use();
                        }
                    }
                    Fill(new Rect(bar.x + 5, r.y + 2, 3, r.height - 4), Line);
                    Fill(new Rect(bar.x + 4, r.y + track * Offset / max, 5, thumb), ui.Hot(bar) ? Sand : Muted);
                    r.width -= 13;
                }
                int start = Mathf.FloorToInt(Offset / step);
                int end = Mathf.Min(count, Mathf.CeilToInt((Offset + r.height) / step));
                var clip = Pixels(r);
                GUI.BeginGroup(clip);
                float parentX = PageX;
                PageX += clip.x;
                try
                {
                    for (int i = start; i < end; i++) draw(i, i * step - Offset, r.width);
                }
                finally { PageX = parentX; GUI.EndGroup(); }
            }
        }

        static string Value(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
        static string Ended(RaidInfo r) => (r.Ended.Kind == DateTimeKind.Utc ? r.Ended.ToLocalTime() : r.Ended).ToString("dd.MM.yyyy   HH:mm");
        static Color32 ResultColor(RaidInfo r) => r.Result == "ВЫЖИЛ" ? new Color32(148,192,87,255) : r.Result == "УБИТ" ? Red : Muted;
        static string Location(RaidInfo r) => string.IsNullOrWhiteSpace(r.MapKey) ? r.Map : r.MapKey;
        internal static string MapName(string id, bool knownOnly = false) => Map(id, knownOnly).name;

        // IDs match the first location banners in SPT 4.1.6. File names never come from the recording.
        static (string name, string banner) Map(string id, bool knownOnly = false)
        {
            switch (id?.Trim().ToLowerInvariant())
            {
                case "bigmap": case "customs": return (Language.Pick("Таможня", "Customs"), "67e4046922d6081b78031dda.png");
                case "factory4_night": return (Language.Pick("Завод · Ночь", "Factory · Night"), "67e40482bec96f5d8e09732b.png");
                case "factory_event": case "factory4_day": case "factory": return (Language.Pick("Завод", "Factory"), "67e40482bec96f5d8e09732b.png");
                case "interchange": return (Language.Pick("Развязка", "Interchange"), "67e40496bec96f5d8e09732c.jpg");
                case "laboratory_dark": case "laboratory_event": case "laboratory": return (Language.Pick("Лаборатория", "The Lab"), "67e4049a22d6081b78031ddd.jpg");
                case "labyrinth": return (Language.Pick("Лабиринт", "Labyrinth"), "67eac08e7364605a61079cc8.png");
                case "lighthouse": return (Language.Pick("Маяк", "Lighthouse"), "67e4049dbec96f5d8e09732d.jpg");
                case "rezervbase": case "reservebase": return (Language.Pick("Резерв", "Reserve"), "67e404a022d6081b78031dde.jpg");
                case "sandbox_start": case "sandbox_high": case "sandbox": return (Language.Pick("Эпицентр", "Ground Zero"), "67e404a9bec96f5d8e09732e.jpg");
                case "shoreline": return (Language.Pick("Берег", "Shoreline"), "67e404ccbec96f5d8e097330.jpg");
                case "tarkovstreets": case "streets of tarkov": return (Language.Pick("Улицы Таркова", "Streets of Tarkov"), "67e4046dbec96f5d8e09732a.jpg");
                case "woods": return (Language.Pick("Лес", "Woods"), "67e404e4bec96f5d8e097332.jpg");
                case "icebreaker": return (Language.Pick("Ледокол", "Icebreaker"), null);
                case "terminal": return (Language.Pick("Терминал", "Terminal"), null);
                default: return (knownOnly ? "unknown" : string.IsNullOrWhiteSpace(id) ? Language.Pick("Локация", "Location") : id, null);
            }
        }

        Texture2D Thumbnail(string location)
        {
            string file = Map(location).banner;
            if (file == null) return null;
            if (images.TryGetValue(file, out var cached)) return cached;
            Texture2D image = null;
            try
            {
                string root = Path.GetDirectoryName(Application.dataPath);
                string dir = Path.Combine(root, "SPT_Runtime");
                if (!Directory.Exists(dir)) dir = Path.Combine(root, "SPT");
                string source = Path.Combine(dir, "SPT_Data", "images", "banners", file);
                if (File.Exists(source))
                {
                    var data = File.ReadAllBytes(source);
                    image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(image, data, true))
                    {
                        Object.Destroy(image);
                        image = null;
                    }
                }
            }
            catch (Exception ex)
            {
                if (image) Object.Destroy(image);
                image = null;
                Plugin.Log.LogWarning("Archive thumbnail", ex);
            }
            return images[file] = image;
        }
    }
}

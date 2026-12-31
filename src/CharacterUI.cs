using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class ArchiveUI
    {
        readonly CharacterPanel character = new CharacterPanel();
        readonly ArchivePortrait portrait = new ArchivePortrait();
        bool failed;
        int runs, frags, survived;
        float seconds;
        Vector2 origin;

        void PrepareCharacter(RaidInfo raid)
        {
            CloseHits();
            portrait.Dispose();
            character.Dispose();
            ShowPage(raid);
        }

        void ShowPage(RaidInfo raid)
        {
            if (raid == null) return;
            Plugin.Log.Note($"Archive selection | map={ReplayLog.Map(raid.Map)} duration={raid.Duration:F2} page={page} snapshot={raid.EquipmentSnapshot?.Length ?? 0}");
            menu.SetBackground(true);
            if (page == Page.Hits)
            {
                OpenHits(raid);
                return;
            }
            if (page == Page.History)
            {
                runs = frags = survived = 0;
                seconds = 0;
                foreach (var item in all)
                {
                    if (item.Actors[item.LocalActor].Name != raid.Actors[raid.LocalActor].Name) continue;
                    runs++;
                    frags += item.Kills.Count;
                    seconds += item.Duration;
                    if (item.Result == "ВЫЖИЛ") survived++;
                }
                if (!portrait.Loaded) portrait.Show(raid, library.Folder(raid));
                return;
            }
            failed = false;
            try
            {
                if (!character.Ready) character.Show(menu.ArchiveCanvas, raid, library.Folder(raid));
                // UpdateSlide positions both canvases together during navigation.
                if (!tabs.Active)
                {
                    var bounds = ArchiveBounds();
                    origin = Pixels(bounds).position;
                    PlaceCharacter(CharacterRect(bounds));
                }
            }
            catch (Exception ex)
            {
                character.Dispose();
                failed = true;
                Plugin.Log.LogError("Панель персонажа", ex);
            }
        }

        public void Suspend()
        {
            CloseHits();
            character.Dispose();
            portrait.Dispose();
            menu.SetBackground(false);
        }

        public void Resume()
        {
            screenFade.Reveal();
            PrepareCharacter(settingsOpen ? null : selected);
        }

        Rect PlaceCharacter(Rect r)
        {
            var body = new Rect(r.x + 5, r.y + 76, r.width - 10, r.height - 86);
            var pixelRect = Pixels(body);
            pixelRect.position += origin;
            character.Place(pixelRect);
            return body;
        }

        void Profile(Rect r)
        {
            var actor = selected.Actors[selected.LocalActor];
            Picture(r, Booth, Color.white);
            float h = Mathf.Min(r.height - 115, r.width * 1.33f);
            float cx = r.center.x + 12;
            var photo = new Rect(cx - h/3, r.yMax-115-h, h*2/3, h);
            if (portrait.Image) Picture(photo, portrait.Image, Color.white);
            else
            {
                Icon(Glyph.Person, cx-55, r.center.y-60, 110, Muted);
                Label(r.x, r.center.y+10, r.width, 40,
                    portrait.Failed ? Language.Pick("Модель недоступна", "Model unavailable") :
                        Language.Pick("Загрузка модели…", "Loading model…"), 18, Muted, false, TextAnchor.MiddleCenter);
            }
            Icon(Glyph.Person, r.x+21, r.y+54, 41, Muted);
            Label(r.x+78, r.y+12, 118, 82, actor.Level > 0 ? actor.Level.ToString() : "—", 56, White);
            var badge = portrait.Badge;
            if (badge && Event.current.type == EventType.Repaint)
            {
                var t = badge.texture;
                var area = badge.rect;
                float scale = 106 / Mathf.Max(area.width, area.height);
                DrawSprite(Pixels(new Rect(r.x+75-area.width*scale/2, r.y+115, area.width*scale, area.height*scale)),
                    t, new Rect(area.x/t.width, area.y/t.height, area.width/t.width, area.height/t.height), Color.white);
            }
            else if (!badge)
            {
                Fill(new Rect(r.x+25, r.y+124, 112, 47), Ink);
                Label(r.x+25, r.y+124, 112, 47, Language.Saved(actor.Side), 22, Sand, true, TextAnchor.MiddleCenter);
            }
            float x = r.xMax-178;
            Label(x, r.y+17, 162, 25, Language.Pick("Выживаемость", "Survival") + "   " +
                (100f*survived/Math.Max(1,runs)).ToString("0") + "%", 15, Muted, false, TextAnchor.MiddleRight);
            Label(x, r.y+42, 162, 25, Language.Pick("В рейдах", "In raids") + "   " + Clock(seconds), 15, Muted, false, TextAnchor.MiddleRight);
            Stripes(new Rect(r.x, r.yMax-109, r.width, 86));
            Label(r.x, r.yMax-117, r.width, 41, actor.Name, 25, Gold, false, TextAnchor.MiddleCenter);
            Label(r.x, r.yMax-76, r.width, 36, Language.Pick("РЕЙДЫ  ", "RAIDS  ") + runs +
                Language.Pick("      /      УБИЙСТВА  ", "      /      KILLS  ") + frags, 17, Muted, true, TextAnchor.MiddleCenter);
        }

        void Character(Rect r)
        {
            // Keep the body transparent for the native EFT equipment and container views.
            Frame(r, Line);
            var bar = new Rect(r.x+1, r.y+1, r.width*.515f, 76);
            Fill(bar, new Color32(11,17,22,223));
            Fill(new Rect(bar.x, bar.yMax-1, bar.width, 1.5f), Line);
            Label(bar.x, bar.y, bar.width, bar.height, Language.Pick("СНАРЯЖЕНИЕ", "GEAR") + "     /     " +
                selected.Actors[selected.LocalActor].Name, 21, White, false, TextAnchor.MiddleCenter);
            if (failed)
            {
                Label(r.x, r.center.y - 20, r.width, 40, Language.Pick("Не удалось показать снаряжение этой записи.", "Could not display the gear for this recording."),
                      16, Muted, false, TextAnchor.MiddleCenter);
                return;
            }
            if (!interactive) return;
            var body = PlaceCharacter(r);
            if (Hot(body)) character.InputEvent(Event.current, origin);
        }
    }
}

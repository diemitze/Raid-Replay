using System;
using System.Collections.Generic;
using UnityEngine;
using static RaidReplay.ReplayUI;
using static RaidReplay.Language;

namespace RaidReplay
{
    internal sealed partial class ArchiveUI
    {
        enum HitFilter { All, Incoming, Outgoing }
        readonly HitView hitView = new();
        readonly Scroller hitScroll = new();
        readonly List<HitRecord> visibleHits = new();
        static readonly Color32 Outgoing = new(115, 199, 215, 255);
        HitFilter hitFilter;
        HitTape hits;
        HitRecord activeHit, ammoTip;
        bool hitsFailed;
        string hitDirectory;
        int incoming;

        void CloseHits()
        {
            hitView.Dispose();
            hitDirectory = null;
            hits = null;
            visibleHits.Clear();
            activeHit = ammoTip = null;
            hitsFailed = false;
        }

        void OpenHits(RaidInfo raid)
        {
            try
            {
                hitDirectory = library.Folder(raid);
                hits = HitTape.Load(hitDirectory, raid);
                if (hits == null) return;
                incoming = hits.Incoming;
                FilterHits(HitFilter.All);
            }
            catch (Exception ex)
            {
                hitsFailed = true;
                Plugin.Log.LogWarning("Открытие попаданий", ex);
            }
        }

        void FilterHits(HitFilter filter)
        {
            hitFilter = filter;
            hitScroll.Offset = 0;
            visibleHits.Clear();
            foreach (var hit in hits.Events)
                if (filter == HitFilter.All || hits.IsIncoming(hit) == (filter == HitFilter.Incoming))
                    visibleHits.Add(hit);
            if (visibleHits.Count > 0) SelectHit(visibleHits[0]);
            else { activeHit = null; hitView.Dispose(); }
        }

        void SelectHit(HitRecord hit)
        {
            activeHit = hit;
            hitView.Show(hitDirectory, selected, hit);
        }

        static string LossText(float value) => value < 0 ? "—" : value is > 0 and < .05f ? "<0.1" : value.ToString("0.#");
        static string PartName(int i) => Saved(RaidCapture.BodyPart((EBodyPart)i));
        static string HitTime(float seconds) => Clock(seconds) + "." + ((int)(seconds * 100) % 100).ToString("00");

        static string AmmoText(HitRecord hit, bool full = false) => hit.Kind switch {
            HitKind.Fragment => Pick("Осколок", "Fragment"),
            HitKind.Strike => Pick("Ближний бой", "Melee"),
            HitKind.Blast => Pick("Взрыв", "Explosion"),
            _ => Value(ItemText.Name(hit.AmmoId, hit.Ammo, !full))
        };

        void DrawHits(Rect r)
        {
            ammoTip = null;
            var body = new Rect(0, 80, r.width, r.height-160);
            if (hitsFailed || hits == null || hits.Events.Count == 0)
            {
                Box(body);
                Icon(hitsFailed ? Glyph.Alert : Glyph.Aperture, body.center.x-27, body.center.y-78, 54, Sand);
                string title = hitsFailed ? Pick("Не удалось прочитать попадания", "Could not read the hit data")
                    : hits == null ? Pick("В записи нет данных о попаданиях", "Hit data unavailable for this recording")
                    : Pick("В этом рейде не было попаданий", "No hits in this raid");
                Label(0, body.center.y-35, body.width, 40, title, 26, White, true, TextAnchor.MiddleCenter);
                string hint = hitsFailed ? Pick("Остальные данные рейда доступны в архиве.", "The rest of the recording is still available.")
                    : hits == null ? Pick("3D-разбор доступен для новых записей. Этот рейд можно смотреть как обычно.",
                        "3D analysis is available for new recordings. You can still watch this raid.")
                    : Pick("Здесь будут показаны ваши попадания и попадания по вам.", "Hits dealt and received appear here.");
                Label(0, body.center.y+7, body.width, 44, hint, 18, Muted, false, TextAnchor.MiddleCenter);
                if (Button(new Rect(body.center.x-99, body.center.y+76, 198, 41), Glyph.Archive,
                    Pick("К АРХИВУ", "BACK TO ARCHIVE"))) SelectPage(Page.History);
                return;
            }
            float left = Mathf.Clamp(r.width*.229f, 372, 438);
            float right = Mathf.Clamp(r.width*.20f, 318, 375);
            float height = Mathf.Min(body.height, 70 + 75*Mathf.Clamp(visibleHits.Count, 3, 10));
            HitList(new Rect(22, body.y, left, height));
            if (activeHit != null)
            {
                HitModel(r, new Rect(left+48, 96, r.width-left-right-90, r.height-176), activeHit);
                HitDetails(new Rect(r.xMax-right-24, body.y, right, 205), activeHit);
            }
            else
                Label(left+55, body.center.y-20, r.width-left-80, 40,
                    Pick("Нет попаданий в этой группе", "No hits in this group"), 21, Muted, false, TextAnchor.MiddleCenter);
            if (ammoTip != null) AmmoTooltip(r, ammoTip);
        }

        void HitList(Rect r)
        {
            Fill(r, new Color32(6,12,15,162));
            Frame(r, Line);
            float width = (r.width-32)/3;
            void FilterButton(HitFilter type, string name, int count)
            {
                var rect = new Rect(r.x+12+(width+4)*(int)type, r.y+12, width, 39);
                if (Button(rect, Glyph.None, name+"  "+count, hitFilter == type ? Surface.Solid : Surface.Card)
                    && hitFilter != type) FilterHits(type);
            }
            FilterButton(HitFilter.All, Pick("Все", "All"), hits.Events.Count);
            FilterButton(HitFilter.Incoming, Pick("По мне", "Received"), incoming);
            FilterButton(HitFilter.Outgoing, Pick("По врагам", "Dealt"), hits.Events.Count-incoming);
            hitScroll.Draw(this, new Rect(r.x+5, r.y+61, r.width-10, r.height-68), visibleHits.Count, 75, (i, y, w) =>
            {
                var hit = visibleHits[i];
                bool chosen = activeHit == hit, received = hits.IsIncoming(hit);
                Color tint = received ? Red : Outgoing;
                var row = new Rect(0, y, w, 73);
                Fill(row, chosen ? new Color32(65, 73, 71, 183) : Hot(row) ? new Color32(48,61,65,161) : new Color32(15,20,23,56));
                Fill(new Rect(0, y, 4, row.height), tint);
                if (chosen) Frame(row, Gold);
                Label(13, y+7, 107, 30, HitTime(hit.Time), hit.Time >= 3600 ? 15 : 18, White);
                Label(13, y+38, 107, 27, received ? Pick("ПО МНЕ", "RECEIVED") : Pick("ПО ВРАГУ", "DEALT"), 14, tint, true);
                string who = received ? hit.Shooter : selected.Actors[hit.Victim].Name;
                Label(110, y+6, w-192, 31, Value(who), 19, White, chosen);
                Label(110, y+38, 112, 27, PartName(hit.Part), 16, Muted);
                var ammo = new Rect(219, y+38, w-256, 27);
                bool hot = hit.Kind == HitKind.Bullet && Hot(ammo);
                Label(ammo.x, ammo.y, ammo.width, ammo.height, AmmoText(hit), 16, hot ? Gold : Sand);
                if (hot) ammoTip = hit;
                Label(w-100, y+5, 85, 32, LossText(hit.Total), 21, White, true, TextAnchor.MiddleRight);
                if (hit.Lethal) Icon(Glyph.Skull, w-34, y+52, 18, Red);
                if (Clicked(row) && !chosen) SelectHit(hit);
            });
        }

        void HitDetails(Rect r, HitRecord hit)
        {
            Fill(r, new Color32(6,12,15,185));
            Frame(r, Line);
            float x = r.x+18, y = r.y, w = r.width-36;
            bool received = hits.IsIncoming(hit);
            Label(x, y+9, w-105, 28, received ? Pick("ПО МНЕ","RECEIVED") : Pick("ПО ПРОТИВНИКУ","DEALT"),
                16, received ? Red : Outgoing, true);
            Label(x+w-105, y+9, 105, 28, HitTime(hit.Time), 16, Sand, false, TextAnchor.MiddleRight);
            Label(x, y+39, w-106, 40, PartName(hit.Part), 24, White, true);
            string total = hit.Loss == null ? "—" : (hit.Total>0 ? "−" : "")+LossText(hit.Total)+" HP";
            Label(x+w-127, y+39, 127, 40, total, 23, Gold, true, TextAnchor.MiddleRight);
            var ammo = new Rect(x, y+80, w, 52);
            bool hot = hit.Kind == HitKind.Bullet && Hot(ammo);
            Label(x, ammo.y, w, ammo.height, AmmoText(hit, true), 17, hot ? Gold : White, false, TextAnchor.MiddleLeft, true);
            if (hot) ammoTip = hit;
            Fill(new Rect(x, y+137, w, 1), Line);
            if (hit.Kind == HitKind.Bullet)
            {
                string damage = hit.BaseDamage < 0 ? "—" : hit.BaseDamage.ToString();
                string pen = hit.Penetration < 0 ? "—" : hit.Penetration.ToString();
                Label(x, y+147, w/2, 45, Pick("Урон  ","Damage  ")+damage, 17, Sand);
                Label(x+w/2, y+147, w/2, 45, Pick("Пробитие  ","Penetration  ")+pen, 17, Sand, false, TextAnchor.MiddleRight);
            }
            else Label(x, y+147, w, 45, Value(received ? hit.Shooter : selected.Actors[hit.Victim].Name), 18, Sand);
        }

        static void AmmoTooltip(Rect r, HitRecord hit)
        {
            var mouse = Event.current.mousePosition / Scale;
            float x = Mathf.Clamp(mouse.x+17, 0, r.width-326);
            float y = mouse.y+145 > r.yMax ? mouse.y-142 : mouse.y+16;
            Box(new Rect(x, y, 326, 128), Surface.Modal);
            Label(x+15, y+6, 296, 50, AmmoText(hit, true), 17, Gold, true, TextAnchor.MiddleLeft, true);
            void Stat(float top, string name, int value)
            {
                Label(x+15, top, 198, 29, name, 17, Muted);
                Label(x+213, top, 97, 29, value < 0 ? "—" : value.ToString(), 18, White, true, TextAnchor.MiddleRight);
            }
            Stat(y+58, Pick("Базовый урон", "Base damage"), hit.BaseDamage);
            Stat(y+87, Pick("Пробитие", "Penetration"), hit.Penetration);
        }
    }
}

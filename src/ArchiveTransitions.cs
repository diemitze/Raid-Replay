using System;
using UnityEngine;
using static RaidReplay.ReplayUI;

namespace RaidReplay
{
    internal sealed partial class ArchiveUI
    {
        Page VisiblePage => settingsOpen ? Page.Settings : page;
        Page? pendingPage;
        Action pendingWatch;
        ScreenFade screenFade;
        int slideX, slideWidth;
        int PreviousX => tabs.OutgoingX(slideX, slideWidth);
        bool Switching => pendingPage.HasValue || pendingWatch != null || !screenFade.Clear;

        void CancelTransitions()
        {
            pendingPage = null;
            pendingWatch = null;
            screenFade = default;
            tabs = default;
            slideX = 0;
        }

        void SwitchTo(Page next)
        {
            if (pendingWatch == null) pendingPage = VisiblePage == next ? null : next;
        }

        void FinishSlide()
        {
            // Keep at most one raid's detached portrait and gear while browsing.
            // Selection, playback and archive close dispose both. The hit scene
            // needs the portrait's layer to itself before its first Update.
            if (tabs.Previous == Page.Hits) CloseHits();
            if (VisiblePage == Page.Hits)
            {
                portrait.Freeze();
                character.Dispose();
            }
            else if (tabs.Previous == Page.Gear) character.Hide();
        }

        void BeginSlide(Page next)
        {
            var from = VisiblePage;
            bool reverse = tabs.Active && tabs.Previous == next;
            if (from == Page.Gear) character.CloseWindows();
            settingsOpen = next == Page.Settings;
            if (settingsOpen && archiveBytes?.IsCompleted != false) MeasureArchive();
            if (!settingsOpen) page = next;
            tabs.Start(from, next, Time.unscaledTimeAsDouble);
            if (!reverse && !settingsOpen) ShowPage(selected);
            if (!tabs.Active) FinishSlide();
        }

        void UpdateSlide()
        {
            if (!tabs.Active && !pendingPage.HasValue) return;
            if (pendingPage is Page next && tabs.CanStart(next))
            {
                pendingPage = null;
                Try(() => BeginSlide(next));
            }
            else
            {
                tabs.Advance(Time.unscaledTimeAsDouble);
                if (!tabs.Active) FinishSlide();
            }

            // During Archive <-> Gear the divider, details and footer stay fixed.
            slideWidth = tabs.SharedDetails
                ? Mathf.RoundToInt(Pixels(ArchiveBounds()).x + Pixels(CharacterRect(ArchiveBounds())).width + 8 * Scale)
                : Screen.width;
            slideX = tabs.IncomingX(slideWidth);
            // The native inventory canvas is painted before OnGUI.
            if (VisiblePage == Page.Gear || (tabs.Active && tabs.Previous == Page.Gear))
            {
                int x = VisiblePage == Page.Gear ? slideX : PreviousX;
                var bounds = ArchiveBounds();
                origin = Pixels(bounds).position + Vector2.right * x;
                PlaceCharacter(CharacterRect(bounds));
            }
        }

        void Watch(RaidInfo raid, int kill, bool film = false)
        {
            if (Switching) return;
            pendingWatch = () => play(raid, kill, film);
            screenFade.Cover();
        }

        bool AdvanceTransition()
        {
            UpdateSlide();
            if (!screenFade.Covered || pendingWatch == null) return false;
            // Only playback waits under a black overlay. Tab navigation never enters this path.
            if (hitView.Closing) return true;
            if (hitView.Busy)
            {
                hitView.Dispose();
                if (hitView.Closing) return true;
            }
            var next = pendingWatch;
            CancelTransitions();
            Try(next);
            return true;
        }

        internal static void DrawScreenFade(ref ScreenFade fade)
        {
            if (fade.Clear || Event.current.type != EventType.Repaint) return;
            float alpha = fade.Paint(Time.unscaledTimeAsDouble);
            if (alpha > 0) Black(alpha);
        }

        internal static void Black(float alpha)
        {
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, new Color(0, 0, 0, alpha), 0, 0);
        }
    }
}

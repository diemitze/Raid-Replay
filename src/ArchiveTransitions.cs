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
        bool blackShown;
        double fadeStart;
        int slideX;
        bool Switching => pendingPage.HasValue || pendingWatch != null;

        void CancelTransitions()
        {
            pendingPage = null;
            pendingWatch = null;
            blackShown = false;
            tabs = default;
            slideX = 0;
        }

        void SwitchTo(Page next)
        {
            if (!Switching && VisiblePage != next) pendingPage = next;
        }

        void ReleasePage(Page old)
        {
            switch (old)
            {
                case Page.History: portrait.Dispose(); break;
                case Page.Gear: character.Dispose(); break;
                case Page.Hits: CloseHits(); break;
            }
        }

        void BeginSlide(Page next)
        {
            var from = VisiblePage;
            bool reverse = tabs.Active && tabs.Previous == next;
            if (tabs.Active && !reverse) ReleasePage(tabs.Previous);
            if (from == Page.Gear) character.CloseWindows();
            settingsOpen = next == Page.Settings;
            if (!settingsOpen) page = next;
            tabs.Start(from, next, Time.unscaledTimeAsDouble);
            if (!reverse && !settingsOpen) ShowPage(selected);
            if (!tabs.Active) ReleasePage(from);
        }

        void UpdateSlide()
        {
            if (pendingPage is Page next)
            {
                pendingPage = null;
                Try(() => BeginSlide(next));
            }
            else if (tabs.Active)
            {
                tabs.Advance(Time.unscaledTimeAsDouble);
                if (!tabs.Active) ReleasePage(tabs.Previous);
            }
            else return;

            slideX = Mathf.RoundToInt(Screen.width * tabs.Offset);
            // The native inventory canvas is painted before OnGUI.
            if (VisiblePage == Page.Gear || (tabs.Active && tabs.Previous == Page.Gear))
            {
                int x = VisiblePage == Page.Gear ? slideX : tabs.OutgoingX(slideX, Screen.width);
                var bounds = ArchiveBounds();
                origin = Pixels(bounds).position + Vector2.right * x;
                PlaceCharacter(CharacterRect(bounds));
            }
        }

        void Watch(RaidInfo raid, int kill)
        {
            if (Switching) return;
            pendingWatch = () => play(raid, kill);
            fadeStart = Time.unscaledTimeAsDouble;
        }

        bool AdvanceTransition()
        {
            UpdateSlide();
            if (!blackShown) return false;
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

        void DrawWatchFade()
        {
            if (pendingWatch == null || Event.current.type != EventType.Repaint) return;
            float alpha = TabTransition.Fade(Time.unscaledTimeAsDouble - fadeStart);
            Black(alpha);
            blackShown = alpha >= 1;
        }

        internal static void Black(float alpha)
        {
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, new Color(0, 0, 0, alpha), 0, 0);
        }
    }
}

using System;

namespace RaidReplay
{
    internal enum Page { History, Gear, Hits, Settings }

    // Only advance on repaint. A switch may release its old resources only
    // after a fully covered frame has actually been sent to the screen.
    internal struct ScreenFade
    {
        const double Duration = .180;
        double position;
        double? last;
        bool covering;
        public bool Covered { get; private set; }
        public bool Clear => !covering && position <= 0;

        public void Reveal() => this = new ScreenFade { position = Duration };
        public void Cover()
        {
            if (covering) return;
            covering = true;
            last = null;
        }

        public float Paint(double now)
        {
            double dt = Math.Clamp(now - (last ?? now), 0, 1d / 30);
            last = now;
            position = Math.Clamp(position + (covering ? dt : -dt), 0, Duration);
            Covered = covering && position >= Duration;
            return TabTransition.Fade(position);
        }
    }

    internal struct TabTransition
    {
        internal const double Duration = .240;
        double last, elapsed;
        Page target;
        float markerFrom;
        int direction;

        public Page Previous { get; private set; }
        public bool Active => direction != 0 && elapsed < Duration;
        float Remaining => 1 - Smooth(elapsed / Duration);
        public float Offset => direction * Remaining;
        public float Marker => (int)target + (markerFrom - (int)target) * Remaining;
        // Only two pages can be visible. A third destination waits for the current
        // pair to settle. Clicking the outgoing page can reverse immediately.
        public bool CanStart(Page next) => !Active || next == Previous;
        public bool SharedDetails => Active &&
            (Previous == Page.History && target == Page.Gear || Previous == Page.Gear && target == Page.History);
        public bool SharedFooter => Active && Previous != Page.Hits && target != Page.Hits;

        public void Start(Page from, Page to, double now)
        {
            if (!CanStart(to)) return;
            bool reverse = Active;
            markerFrom = from == Page.Settings ? (int)to : (int)from;
            elapsed = reverse ? Duration - elapsed : 0;
            last = now;
            Previous = from;
            target = to;
            direction = Math.Sign((int)to - (int)from);
        }

        public void Advance(double now)
        {
            if (!Active) return;
            // A slow Unity frame during scene preparation must not eat the whole swipe.
            elapsed = Math.Min(Duration, elapsed + Math.Clamp(now - last, 0, 1d / 30));
            last = now;
        }

        // Always round the same physical edge, even when direction changes
        // halfway through an odd-width panel.
        public int IncomingX(int width)
        {
            if (!Active) return 0;
            double travel = direction > 0 ? elapsed : Duration - elapsed;
            int edge = (int)Math.Round(width * Smooth(travel / Duration));
            return (direction > 0 ? width : 0) - edge;
        }

        public int OutgoingX(int incoming, int width) => incoming - direction * width;

        static float Smooth(double fraction)
        {
            float t = (float)Math.Clamp(fraction, 0, 1);
            return t * t * (3 - 2 * t);
        }

        public static float Fade(double elapsed) => Smooth(elapsed / .180);
    }
}

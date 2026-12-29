using System;

namespace RaidReplay
{
    internal enum Page { History, Gear, Hits, Settings }

    // A horizontal triangle filter. Grow the radius with speed, keeping adjacent
    // taps one pixel apart so thin type produces a continuous streak.
    internal readonly struct SwipeBlur
    {
        public readonly float Strength;
        public float Radius => 7 * Strength;
        readonly int reach;
        readonly float glyphScale;
        public int Count => 1 + 2 * reach;

        public SwipeBlur(float strength)
        {
            Strength = strength;
            reach = (int)Math.Ceiling(7 * strength);
            float total = (1 + 7 * strength) * (1 + 2 * reach) - reach * (reach + 1);
            // A little extra opacity compensates for overlap between transparent glyphs.
            glyphScale = (1 + .4f * strength) / total;
        }

        public static int Shift(int tap) => (tap & 1) == 0 ? tap / 2 : -(tap + 1) / 2;

        public float OverlayAlpha(int tap)
        {
            // Source-over alpha is the next weight divided by the accumulated weight
            // including this tap. This keeps both sides balanced and flat colors unchanged.
            int d = (tap + 1) / 2;
            float peak = 1 + Radius;
            float sum = (tap + 1) * peak - d * (d + 1 - (tap & 1));
            return (peak - d) / sum;
        }

        public float GlyphAlpha(int tap) =>
            reach == 0 ? 1 : (1 + Radius - (tap + 1) / 2) * glyphScale;
    }

    internal struct TabTransition
    {
        const double Duration = .160;
        double last, elapsed;
        Page target;
        float markerFrom;
        int direction;

        public Page Previous { get; private set; }
        public bool Active => direction != 0 && elapsed < Duration;
        float Remaining => 1 - Smooth(elapsed / Duration);
        public float Offset => direction * Remaining;
        public float Marker => (int)target + (markerFrom - (int)target) * Remaining;
        public SwipeBlur Blur
        {
            get
            {
                if (!Active) return default;
                // Normalized velocity of the smoothstep used for the page position.
                double t = elapsed / Duration;
                return new SwipeBlur((float)(4 * t * (1 - t)));
            }
        }

        public void Start(Page from, Page to, double now)
        {
            bool reverse = Active && Previous == to && target == from;
            markerFrom = from == Page.Settings ? (int)to : Active && !reverse ? Marker : (int)from;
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

        // Derive both edges from the same rounded pixel, including the final subpixel.
        public int OutgoingX(int incoming, int width) => incoming - direction * width;

        static float Smooth(double fraction)
        {
            float t = (float)Math.Clamp(fraction, 0, 1);
            return t * t * (3 - 2 * t);
        }

        public static float Fade(double elapsed) => Smooth(elapsed / .180);
    }
}

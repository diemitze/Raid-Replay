using System;
using System.Collections.Generic;

namespace RaidReplay
{
    // One point per recorded local kill. Labels may share a bubble when the points are dense.
    internal sealed class KillTimeline
    {
        internal sealed class Bubble
        {
            public int First, Last, Row;
            public float Left;
            public int Next(int selected) => selected >= First && selected < Last ? selected + 1 : First;
        }

        readonly List<Kill> kills;
        readonly float duration;
        public readonly List<Bubble> Bubbles = new List<Bubble>();
        public readonly float[] Points;
        public readonly float LabelWidth;
        public int Rows { get; private set; }
        float lastWidth = -1;

        public KillTimeline(RaidInfo info)
        {
            kills = info.Kills;
            duration = info.Duration;
            Points = new float[kills.Count];
            LabelWidth = duration >= 3600 ? 132 : 96;
        }

        public void Layout(float width)
        {
            if (width == lastWidth) return;
            width = Math.Max(LabelWidth, width);
            lastWidth = width;
            Bubbles.Clear();
            Rows = 0;
            var free = new float[2];
            for (int i = 0; i < kills.Count; ++i)
            {
                float point = Points[i] = duration > 0 ? Math.Min(1, Math.Max(0, kills[i].Time / duration)) * width : 0;
                float ideal = Math.Min(width - LabelWidth, Math.Max(0, point - LabelWidth / 2));
                int row = free[0] <= ideal ? 0 : free[1] <= ideal ? 1 : free[0] <= free[1] ? 0 : 1;
                float left = Math.Max(ideal, free[row]);
                if (left > width - LabelWidth || left > ideal + 35)
                {
                    Bubbles[Bubbles.Count - 1].Last = i;
                    continue;
                }
                Rows = Math.Max(Rows, row + 1);
                Bubbles.Add(new Bubble { First = i, Last = i, Row = row, Left = left });
                free[row] = left + LabelWidth + 9;
            }
        }

        public int Nearest(float x, float radius)
        {
            int best = -1;
            for (int i = 0; i < Points.Length; ++i)
            {
                float delta = Math.Abs(x - Points[i]);
                if (delta > radius) continue;
                radius = delta;
                best = i;
            }
            return best;
        }

        public float LeadIn(int index) => Math.Min(duration, Math.Max(0, kills[index].Time - 2));

        // Compare event times, not seek destinations. Several kills can have the same lead-in at zero.
        public int Adjacent(float time, int selected, bool forward)
        {
            if (selected >= 0 && selected < kills.Count && time <= kills[selected].Time + .1f)
            {
                int next = selected + (forward ? 1 : -1);
                return next >= 0 && next < kills.Count ? next : -1;
            }
            if (forward)
            {
                for (int i = 0; i < kills.Count; ++i)
                    if (kills[i].Time > time || time == 0) return i;
            }
            else
            {
                for (int i = kills.Count - 1; i >= 0; --i)
                    if (kills[i].Time < time) return i;
            }
            return -1;
        }
    }
}

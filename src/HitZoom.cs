using System;

namespace RaidReplay
{
    // Work in log scale so each wheel step changes magnification by the same ratio.
    internal sealed class HitZoom
    {
        readonly SmoothValue zoom = new(.00015f);
        internal float Scale => MathF.Exp(zoom.Current);

        internal void Reset() => zoom.Snap(0);
        internal bool Advance(float seconds) => zoom.Advance(seconds);

        internal void Scroll(float delta, float initialDistance)
        {
            if (!float.IsFinite(delta) || delta == 0) return;
            float min = Math.Max(.38f, initialDistance / HitFog.MaxZoomDistance);
            zoom.Move(-delta*.095f, MathF.Log(min), MathF.Log(5));
        }
    }

    internal sealed class SmoothValue
    {
        const float Speed = 30f;
        readonly float tolerance;
        float current, target, velocity;
        internal float Current => current;
        internal SmoothValue(float tolerance) => this.tolerance = tolerance;

        internal void Snap(float value)
        {
            current = target = value;
            velocity = 0;
        }

        internal void Move(float delta, float min, float max)
        {
            if (!float.IsFinite(delta)) return;
            target = Math.Clamp(target + delta, min, max);
            if ((target-current)*velocity <= 0) velocity = 0;
        }

        internal void Limit(float max)
        {
            if (current > max || max == 0) Snap(max);
            else if (target > max) target = max;
        }

        internal bool Advance(float seconds)
        {
            if (current == target || seconds <= 0) return false;
            // Exact critically damped response. Cap the first step after a stalled frame.
            float dt = Math.Min(seconds, .05f);
            float error = current-target;
            float slope = velocity + Speed*error;
            float decay = MathF.Exp(-Speed*dt);
            float next = (error + slope*dt)*decay;
            if (Math.Abs(next) < tolerance || next*error <= 0)
            {
                current = target;
                velocity = 0;
            }
            else
            {
                current = target + next;
                velocity = (velocity - Speed*slope*dt)*decay;
            }
            return true;
        }
    }
}

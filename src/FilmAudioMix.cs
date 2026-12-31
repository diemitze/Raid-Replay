using System;
using System.Collections.Generic;
using System.Numerics;

namespace RaidReplay
{
    // Position each event on the same integer output clock as the video.
    // Source samples are mono so the camera controls the stereo image.
    internal sealed class FilmAudioMix
    {
        sealed class Voice
        {
            public float[] Samples;
            public Vector3 Position;
            public double Start, Stop, Frequency;
            public float Gain, Near, Far, Left = -1, Right;
            public bool Loop;
        }

        readonly List<Voice> voices = new();
        readonly int frames;
        readonly double input, output, step;
        readonly float[] sum;
        public int Values => frames * 2;
        public bool Full => voices.Count >= 64;

        public FilmAudioMix(float start, float end, int fps, float speed)
        {
            if (fps is not (24 or 30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
            if (!(speed > 0 && start < end)) throw new ArgumentException("Invalid audio range.");
            input = start;
            output = end;
            step = (double)speed / FilmAudioWav.Rate;
            frames = FilmAudioWav.Rate / fps;
            sum = new float[Values];
        }

        public double Start(int frame) => input + (long)frame * frames * step;
        public double End(int frame) => Math.Min(output, Start(frame + 1));
        public bool Uses(float[] clip)
        {
            foreach (var voice in voices) if (voice.Samples == clip) return true;
            return false;
        }

        public void Add(float[] clip, int frequency, Vector3 point, float time, float duration,
                        float pitch, float gain, float near, float far, bool loop)
        {
            if (Full || clip == null || clip.Length == 0 || duration <= 0 || frequency <= 0 || pitch <= 0) return;
            double rate = frequency * (double)pitch;
            double length = loop ? duration : Math.Min(duration, clip.Length / rate);
            voices.Add(new Voice
            {
                Samples = clip, Position = point, Start = time, Stop = time + length, Frequency = rate,
                Gain = gain, Near = near, Far = far, Loop = loop
            });
        }

        public short[] Mix(int frame, Vector3 camera, Vector3 right)
        {
            double start = Start(frame), end = End(frame);
            Array.Clear(sum);
            for (int i = voices.Count-1; i >= 0; --i)
            {
                var v = voices[i];
                if (v.Stop <= end) voices.RemoveAt(i);
                if (v.Stop <= start || v.Start >= end) continue;

                var offset = v.Position - camera;
                float distance = offset.Length();
                float pan = Math.Clamp(Vector3.Dot(offset, right) / Math.Max(.1f, distance), -1, 1);
                float gain = distance > v.Far ? 0 : v.Gain * v.Near / Math.Max(v.Near, distance);
                float left = gain * MathF.Sqrt(.5f - pan*.5f), r = gain * MathF.Sqrt(.5f + pan*.5f);
                if (v.Left < 0) { v.Left = left; v.Right = r; }
                // Ramp gains across adjacent frames so smooth pans don't generate clicks.
                float dl = (left - v.Left) / frames, dr = (r - v.Right) / frames;
                int first = (int)Math.Round((Math.Max(start, v.Start) - start) / step);
                int limit = (int)Math.Round((Math.Min(end, v.Stop) - start) / step);
                var pcm = v.Samples;
                double cursor = Math.Max(0, (start + first*step - v.Start) * v.Frequency);
                double increment = v.Frequency * step;
                for (int j = first; j < limit; ++j, cursor += increment)
                {
                    if (cursor >= pcm.Length)
                    {
                        if (!v.Loop) break;
                        cursor %= pcm.Length;
                    }
                    int k = (int)cursor;
                    float next = k+1 < pcm.Length ? pcm[k+1] : v.Loop ? pcm[0] : pcm[k];
                    float value = pcm[k] + (next - pcm[k]) * (float)(cursor - k);
                    sum[j*2] += value * (v.Left + dl * j);
                    sum[j*2+1] += value * (v.Right + dr * j);
                }
                v.Left = left;
                v.Right = r;
            }
            // A new block belongs to the video worker once it accepts this frame.
            var result = new short[Values];
            for (int i = 0; i < sum.Length; ++i) result[i] = (short)(32767 * MathF.Tanh(sum[i]));
            return result;
        }
    }
}

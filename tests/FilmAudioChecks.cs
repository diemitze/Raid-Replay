using System;
using System.IO;
using System.Numerics;

namespace RaidReplay
{
    internal static class FilmAudioChecks
    {
        static void Check(bool valid, string reason)
        {
            if (!valid) throw new Exception("Film audio • " + reason);
        }

        static int Peak(short[] values, int side)
        {
            int best = 0, index = -1;
            for (int i = side; i < values.Length; i += 2)
            {
                int v = Math.Abs((int)values[i]);
                if (v > best) { best = v; index = i / 2; }
            }
            return index;
        }

        public static void Run(string root)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "film-mix")).FullName;
            var right = Vector3.UnitX;
            foreach (int fps in new[] { 24, 30, 60 })
            {
                string path = Path.Combine(dir, fps + ".wav");
                var mix = new FilmAudioMix(5, 6, fps, .5f);
                var signal = new float[48000];
                signal[12000] = 1;    // clip began .25s before In, first peak is the first frame
                signal[18000] = -.5f; // another .125s of source playback, at speed .5
                mix.Add(signal, 24000, right, 4.75f, 1, 2, 1, 1, 10, false);
                Check(mix.Uses(signal), "active sound must not be evicted");
                using (var wav = new FilmAudioWav(path, fps, fps * 2))
                {
                    for (int i = 0; i < fps * 2; ++i)
                    {
                        var block = mix.Mix(i, default, right);
                        Check(block.Length == 2*48000/fps && Peak(block, 0) < 0, "sample count or pan");
                        if (i == 0) Check(Peak(block, 1) == 0, "seek to an active sound");
                        wav.Write(block);
                    }
                    Check(wav.Audible && !mix.Uses(signal), "finished voices must be released");
                }
                var bytes = File.ReadAllBytes(path);
                Check(bytes.Length == 44 + 2 * 48000 * 4 &&
                      bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                      BitConverter.ToInt32(bytes, 4) == bytes.Length-8 &&
                      BitConverter.ToInt16(bytes, 22) == 2 && BitConverter.ToInt32(bytes, 24) == 48000 &&
                      BitConverter.ToInt32(bytes, 40) == bytes.Length-44, "WAV header");
                Check(BitConverter.ToInt16(bytes, 44 + 12000*4 + 2) < -10000, "audio clock at " + fps);
            }

            var trimmed = new FilmAudioMix(0, .0125f, 30, 1);
            trimmed.Add(new[] { 1f, 0f }, 48000, -right, .005f, 1, 1, 1, 1, 10, true);
            var partial = trimmed.Mix(0, default, right);
            Check(Peak(partial, 0) == 240 && Peak(partial, 1) < 0 && partial[598*2] > 0 &&
                  !partial.AsSpan(600*2).ContainsAnyExcept((short)0), "loop, sample offset and silence past Out");

            var pan = new FilmAudioMix(0, .5f, 60, 1);
            pan.Add(new[] { .75f }, 48000, right, 0, 1, 1, 1, 1, 10, true);
            var a = pan.Mix(0, default, right);
            var b = pan.Mix(1, default, -right);
            var c = pan.Mix(2, default, -right);
            Check(a[1] > 0 && a[0] == 0 && b[1] == a[1] && b[^2] > b[^1] && c[0] == a[1] && c[1] == 0,
                  "moving camera pan");
            for (int i = 0; i < 80; ++i) pan.Add(new[] { 1f }, 48000, right, 0, 1, 1, 1, 1, 10, true);
            Check(pan.Full && pan.Mix(3, default, -right)[0] == 32767, "voice and amplitude limits");
            using (var silence = new FilmAudioWav(Path.Combine(dir, "quiet.wav"), 30, 1))
            {
                silence.Write(new short[3200]);
                Check(!silence.Audible, "no empty audio track");
            }
            Console.WriteLine("PASS • FilmMaker PCM timing, seek, pan, pitch, loops, trim, WAV");
        }
    }
}

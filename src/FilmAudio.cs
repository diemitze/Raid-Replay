using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Vec = System.Numerics.Vector3;

namespace RaidReplay
{
    internal delegate ShotAudio FilmGunLookup(int actor, out Vector3 position);

    internal sealed partial class ReplaySound
    {
        public FilmAudio CreateFilmAudio(FilmProject project, List<Shot> shots, bool indoor, FilmGunLookup gun)
        {
            if (disposed || Loading || project.TotalFrames == 0 || Count == 0 && shots.Count == 0) return null;
            return new FilmAudio(project, tape, clips, detonations, lens, shots, indoor, gun);
        }
    }

    // Read only the effects referenced by the replay, never the menu, audio
    // listener or desktop output. All Unity access stays on the main thread.
    internal sealed class FilmAudio
    {
        const int Capacity = 16 * 1024 * 1024; // 64 MiB of decoded mono, including active voices
        const int Block = 8192;
        readonly FilmAudioMix mix;
        readonly SoundTape tape;
        readonly AudioClip[] clips;
        readonly Dictionary<Cue, Func<float, AudioClip>> detonations;
        readonly Transform lens;
        readonly List<Shot> shots;
        readonly bool indoor;
        readonly FilmGunLookup gun;
        readonly Dictionary<int, float> previous = new();
        readonly Dictionary<int, float[]> cache = new();
        readonly HashSet<int> failed = new();
        Il2CppStructArray<float> buffer;
        int samples, eventIndex, shotIndex, lastFrame = -1;
        short[] last;
        bool disabled, warned;
        public int Missing { get; private set; }

        internal FilmAudio(FilmProject project, SoundTape tape, AudioClip[] clips,
                           Dictionary<Cue, Func<float, AudioClip>> detonations, Transform lens,
                           List<Shot> shots, bool indoor, FilmGunLookup gun)
        {
            this.tape = tape;
            this.clips = clips;
            this.detonations = detonations;
            this.lens = lens;
            this.shots = shots;
            this.indoor = indoor;
            this.gun = gun;
            mix = new FilmAudioMix(project.In, project.Out, project.Fps, project.Speed);
            while (eventIndex < tape.Cues.Count && tape.Cues[eventIndex].Time < project.In - 120) ++eventIndex;
            while (shotIndex < shots.Count && shots[shotIndex].Time < project.In - 4) ++shotIndex;
        }

        static Vec Point(Vector3 value) => new(value.x, value.y, value.z);
        static bool Music(string name) => name != null &&
            (name.Contains("music", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("soundtrack", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("/tapes/", StringComparison.OrdinalIgnoreCase));

        public short[] Mix(int frame)
        {
            if (frame == lastFrame) return last;
            lastFrame = frame;
            if (!disabled)
            {
                try
                {
                    var eye = lens.position;
                    double start = mix.Start(frame), end = mix.End(frame);
                    while (eventIndex < tape.Cues.Count && tape.Cues[eventIndex].Time < end)
                    {
                        var c = tape.Cues[eventIndex++];
                        if (c.Time + (double)c.Duration <= start || c.Volume <= 0) continue;
                        float distance = (c.Position - eye).magnitude;
                        if (distance > c.Range) continue;
                        if (c.Effect >= 0 && Music(tape.Effects[c.Effect].Bundle)) continue;
                        var clip = c.Effect < 0 ? detonations[c](distance) : clips[c.Effect];
                        Add(clip, c.Position, c.Time, c.Duration, c.Pitch, c.Volume*.72f,
                            Math.Clamp(c.Range*.06f, 1.3f, 12), c.Range, c.Loop);
                    }
                    while (shotIndex < shots.Count && shots[shotIndex].Time < end)
                    {
                        var shot = shots[shotIndex++];
                        if (shot.Actor < 0 || shot.Time + 4 <= start || gun == null) continue;
                        var bank = gun(shot.Actor, out var actor);
                        if (bank == null) continue;
                        float before = previous.GetValueOrDefault(shot.Actor, -1);
                        if (!ShotFilter.Accept(shot, actor, ref before)) continue;
                        previous[shot.Actor] = before;
                        var origin = shot.Points[0];
                        float distance = (origin - eye).magnitude;
                        if (distance > 350 || HasReport(shot, origin)) continue;
                        Add(bank.Clip(distance, indoor, shotIndex), origin, shot.Time, 4, 1, .75f, 10, 350, false);
                    }
                    return last = mix.Mix(frame, Point(eye), Point(lens.right));
                }
                catch (Exception ex)
                {
                    disabled = true;
                    ++Missing;
                    Plugin.Log.LogWarning("FilmMaker • остановлено сведение звука", ex);
                }
            }
            return last = new short[mix.Values];
        }

        bool HasReport(Shot shot, Vector3 origin)
        {
            int i = eventIndex;
            while (i > 0 && tape.Cues[i-1].Time >= shot.Time - .08f) --i;
            for (; i < tape.Cues.Count && tape.Cues[i].Time <= shot.Time + .08f; ++i)
            {
                var c = tape.Cues[i];
                if (c.Effect < 0 || !clips[c.Effect] || (c.Position-origin).sqrMagnitude > 4) continue;
                if (tape.Effects[c.Effect].Bundle.StartsWith("assets/content/audio/banks/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        void Add(AudioClip clip, Vector3 origin, float time, float duration, float pitch,
                 float gain, float near, float far, bool loop)
        {
            if (mix.Full || !clip) { ++Missing; return; }
            int id = clip.GetInstanceID();
            if (!cache.TryGetValue(id, out var pcm))
            {
                if (failed.Contains(id)) { ++Missing; return; }
                try { pcm = Decode(clip); }
                catch (Exception ex)
                {
                    if (!warned) Plugin.Log.LogWarning("FilmMaker • недоступны данные эффекта", ex);
                    warned = true;
                }
                if (pcm == null)
                {
                    ++Missing;
                    if (failed.Count < 8192) failed.Add(id);
                    return;
                }
                samples += pcm.Length;
                cache[id] = pcm;
            }
            mix.Add(pcm, clip.frequency, Point(origin), time, duration, pitch, gain, near, far, loop);
        }

        float[] Decode(AudioClip clip)
        {
            // Compressed-in-memory and streamed clips cannot provide PCM via GetData.
            if (Music(clip.name) || clip.loadType != AudioClipLoadType.DecompressOnLoad ||
                clip.loadState != AudioDataLoadState.Loaded) return null;
            int channels = clip.channels, count = clip.samples;
            if (channels is not (1 or 2) || count < 1 || count > Capacity/4 || clip.frequency <= 0) return null;
            if (samples + count > Capacity)
            {
                foreach (var pair in cache)
                {
                    if (mix.Uses(pair.Value)) continue;
                    cache.Remove(pair.Key);
                    samples -= pair.Value.Length;
                    if (samples + count <= Capacity) break;
                }
                if (samples + count > Capacity) return null;
            }

            var pcm = new float[count];
            int size = Math.Min(Block, count);
            if (buffer == null || buffer.Length != size*channels) buffer = new Il2CppStructArray<float>(size*channels);
            for (int first = 0; first < count; first += size)
            {
                // Offset is per channel. Read a complete final block without wrapping.
                int offset = Math.Min(first, count - size);
                if (!clip.GetData(buffer, offset)) return null;
                var values = buffer.AsSpan();
                for (int i = first; i < offset + size; ++i)
                {
                    int j = (i - offset) * channels;
                    pcm[i] = channels == 1 ? values[j] : (values[j] + values[j+1]) * .5f;
                }
            }
            return pcm;
        }
    }
}

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RaidReplay
{
    // The video writer owns this file. No Unity calls or seeks on its worker.
    internal sealed class FilmAudioWav : IDisposable
    {
        internal const int Rate = 48000;
        const int Channels = 2, Block = Channels * sizeof(short);
        readonly BinaryWriter output;
        readonly int values;
        int remaining;
        public bool Audible { get; private set; }

        public FilmAudioWav(string path, int fps, int totalFrames)
        {
            if (fps is not (24 or 30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
            if (totalFrames <= 0) throw new ArgumentOutOfRangeException(nameof(totalFrames));
            remaining = totalFrames;
            values = Rate / fps * Channels;
            long samples = (long)totalFrames * (Rate / fps);
            long bytes = samples * Block;
            bool rf64 = bytes + 36 > uint.MaxValue;
            output = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None));
            try
            {
                output.Write(rf64 ? "RF64"u8 : "RIFF"u8);
                output.Write(rf64 ? uint.MaxValue : (uint)(bytes + 36));
                output.Write("WAVE"u8);
                if (rf64)
                {
                    output.Write("ds64"u8);
                    output.Write(28);
                    output.Write(bytes + 72);
                    output.Write(bytes);
                    output.Write(samples);
                    output.Write(0);
                }
                output.Write("fmt "u8);
                output.Write(16);
                output.Write((short)1);
                output.Write((short)Channels);
                output.Write(Rate);
                output.Write(Rate * Block);
                output.Write((short)Block);
                output.Write((short)16);
                output.Write("data"u8);
                output.Write(rf64 ? uint.MaxValue : (uint)bytes);
            }
            catch { output.Dispose(); throw; }
        }

        public void Write(short[] pcm)
        {
            if (remaining <= 0 || pcm?.Length != values) throw new InvalidDataException("Invalid PCM frame.");
            if (!Audible) Audible = pcm.AsSpan().ContainsAnyExcept((short)0);
            output.Write(MemoryMarshal.AsBytes(pcm.AsSpan()));
            --remaining;
        }

        public void Dispose() => output.Dispose();
    }
}

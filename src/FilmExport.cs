using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RaidReplay
{
    // Only the main thread touches Unity. The encoder receives an owned copy
    // of the camera pixels, before OnGUI has drawn any panels or guides.
    internal sealed class FilmExport : IDisposable
    {
        readonly FilmExportWriter writer;
        readonly int width, height;
        Texture2D pixels;
        bool useArray;

        public static string Folder => Path.Combine(BepInEx.Paths.BepInExRootPath, "RaidReplay", "Films");
        public string OutputPath => writer.OutputPath;
        public bool CanWrite => writer.CanWrite;
        public int Written => writer.Written;
        public bool Finished => writer.Finished;
        public string Error => writer.Error;
        public string Warning => writer.Warning;

        public FilmExport(int width, int height, int fps, int totalFrames, bool png, bool audio = false)
        {
            this.width = width;
            this.height = height;
            string plugin = Path.GetDirectoryName(typeof(FilmExport).Assembly.Location);
            if (string.IsNullOrEmpty(plugin)) plugin = Path.Combine(BepInEx.Paths.PluginPath, "RaidReplay");
            writer = new FilmExportWriter(Folder, plugin, width, height, fps, totalFrames, png, audio);
        }

        // On success the queue owns this frame's 48 kHz stereo PCM buffer.
        public bool TryWrite(RenderTexture frame, short[] pcm = null)
        {
            if (!CanWrite) return false;
            return writer.TryWrite(buffer =>
            {
                if (!frame || frame.width != width || frame.height != height || !frame.IsCreated())
                    throw new InvalidOperationException(Language.Pick("Нет кадра нужного размера.", "Missing frame or incorrect size."));
                if (!pixels) pixels = new Texture2D(width, height, TextureFormat.RGBA32, false);
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = frame;
                    pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                }
                finally { RenderTexture.active = previous; }

                // A non-mipmapped RGBA32 texture has exactly four bytes per
                // pixel. Avoid allocating another full IL2CPP array each time.
                if (!useArray)
                {
                    try
                    {
                        if (pixels.GetDataSize() == (ulong)buffer.Length)
                        {
                            var data = pixels.GetWritableImageData(0);
                            if (data != IntPtr.Zero)
                            {
                                Marshal.Copy(data, buffer, 0, buffer.Length);
                                return;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is MissingMethodException or EntryPointNotFoundException
                                               or Il2CppInterop.Runtime.Il2CppException) { }
                    useArray = true;
                }
                // Stripped builds may only expose the array version.
                var bytes = pixels.GetRawTextureData();
                if (bytes == null || bytes.Length != buffer.Length)
                    throw new InvalidDataException(Language.Pick("Не удалось прочитать кадр.", "Cannot read camera pixels."));
                bytes.AsSpan().CopyTo(buffer);
            }, pcm);
        }

        public void Dispose()
        {
            writer.Dispose();
            if (pixels) UnityEngine.Object.Destroy(pixels);
            pixels = null;
        }
    }
}

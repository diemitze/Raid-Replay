using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace RaidReplay
{
    // Single producer, single consumer. Keep at most two waiting frames and
    // one being encoded. The editor must retry the same instant on false.
    internal sealed class FilmExportWriter : IDisposable
    {
        const int Capacity = 2;
        readonly Channel<(byte[] Pixels, short[] Audio)> queue = Channel.CreateBounded<(byte[], short[])>(Capacity);
        readonly ConcurrentQueue<byte[]> free = new();
        readonly CancellationTokenSource stop = new();
        readonly Task worker;
        readonly string staging;
        readonly int width, height, fps, total;
        bool disposed;
        volatile string error, warning;
        FilmAudioWav track;

        public string OutputPath { get; }
        public int Written { get; private set; }
        public bool Finished => worker.IsCompleted;
        public string Error => error;
        public string Warning => warning;
        public bool CanWrite => !disposed && Written < total && !Finished && queue.Reader.Count < Capacity;

        internal FilmExportWriter(string folder, string plugin, int width, int height, int fps, int totalFrames,
                                  bool png, bool audio = false)
        {
            if (fps is not (24 or 30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
            if (totalFrames <= 0) throw new ArgumentOutOfRangeException(nameof(totalFrames));
            if (width < 2 || width > 8192 || width % 2 != 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height < 2 || height > 8192 || height % 2 != 0) throw new ArgumentOutOfRangeException(nameof(height));
            this.width = width;
            this.height = height;
            this.fps = fps;
            total = totalFrames;
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            string id = Guid.NewGuid().ToString("N")[..10];
            string name = $"Film_{stamp}_{width}x{height}_{fps}fps_{id}";
            OutputPath = Path.Combine(folder, png ? name : name + ".mp4");
            staging = OutputPath + ".part";
            worker = Task.Run(() => Encode(folder, plugin, png, audio));
        }

        // The callback runs synchronously and is never invoked on a full queue.
        internal bool TryWrite(Action<byte[]> read, short[] pcm = null)
        {
            if (!CanWrite) return false;
            try
            {
                if (!free.TryDequeue(out var buffer))
                    buffer = GC.AllocateUninitializedArray<byte>(width * height * 4);
                read(buffer);
                if (Finished || !queue.Writer.TryWrite((buffer, pcm))) return false;
                if (++Written == total) queue.Writer.TryComplete();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                Dispose();
                return false;
            }
        }

        void WriteAudio(short[] pcm)
        {
            try { track?.Write(pcm); }
            catch { AudioFailure(); }
        }

        void AudioFailure()
        {
            warning = Language.Pick("Не удалось записать звук. Видео сохранено без звука.",
                                    "Audio export failed. Saved video without audio.");
            try { track?.Dispose(); } catch { }
            track = null;
        }

        static void DeleteTemp(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        async Task Encode(string folder, string plugin, bool png, bool audio)
        {
            int created = 0;
            string Name(int index) => Path.Combine(staging, $"frame_{index:D7}.png");
            string wav = png ? Path.Combine(staging, "audio.wav") : staging + ".wav";
            string muxed = staging + ".mux";
            try
            {
                Directory.CreateDirectory(folder);
                string exe = png ? null : FindFfmpeg(plugin);
                if (png) Directory.CreateDirectory(staging);
                if (audio)
                {
                    try { track = new FilmAudioWav(wav, fps, total); }
                    catch { AudioFailure(); }
                }
                if (png)
                {
                    var encoder = new FilmExportPng(width, height);
                    await foreach (var (frame, pcm) in queue.Reader.ReadAllAsync(stop.Token))
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        using var file = new FileStream(Name(created), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        created++;
                        encoder.Write(file, frame);
                        free.Enqueue(frame);
                        WriteAudio(pcm);
                    }
                }
                else await EncodeMovie(exe);

                stop.Token.ThrowIfCancellationRequested();
                if (track != null)
                {
                    try
                    {
                        bool audible = track.Audible;
                        track.Dispose();
                        track = null;
                        if (!audible) DeleteTemp(wav);
                        else if (!png)
                        {
                            // Keep the finished silent movie until both the audio
                            // encode and the lossless video remux have succeeded.
                            await RunFfmpeg(exe, false, "-i", staging, "-i", wav,
                                "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "aac",
                                "-b:a", "256k", "-movflags", "+faststart", "-f", "mp4", muxed);
                            File.Move(muxed, staging, true);
                        }
                    }
                    catch (Exception) when (!stop.IsCancellationRequested) { AudioFailure(); }
                }
                if (audio && (!png || warning != null)) DeleteTemp(wav);
                stop.Token.ThrowIfCancellationRequested();
                if (png) Directory.Move(staging, OutputPath);
                else File.Move(staging, OutputPath);
            }
            catch (Exception ex)
            {
                if (!stop.IsCancellationRequested) error = ex.GetBaseException().Message;
                try { track?.Dispose(); } catch { }
                if (audio) DeleteTemp(wav);
                try
                {
                    if (!png) File.Delete(staging);
                    else if (Directory.Exists(staging) && !File.GetAttributes(staging).HasFlag(FileAttributes.ReparsePoint))
                    {
                        for (int i = 0; i < created; i++) File.Delete(Name(i));
                        Directory.Delete(staging, false);
                    }
                }
                catch (Exception cleanup) { error ??= cleanup.Message; }
            }
            finally
            {
                if (audio && !png) DeleteTemp(muxed);
                queue.Writer.TryComplete();
            }
        }

        static string FindFfmpeg(string plugin)
        {
            string local = Path.Combine(plugin, "ffmpeg.exe");
            if (File.Exists(local)) return local;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string part in path.Split(Path.PathSeparator))
            {
                string dir = part.Trim().Trim('"');
                if (!Path.IsPathFullyQualified(dir)) continue;
                string exe = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(exe)) return exe;
            }
            throw new FileNotFoundException(Language.Pick(
                "Нет FFmpeg. Положите ffmpeg.exe рядом с RaidReplay.dll или выберите PNG.",
                "FFmpeg missing. Place ffmpeg.exe next to RaidReplay.dll or choose PNG."));
        }

        Task EncodeMovie(string exe) => RunFfmpeg(exe, true,
            "-f", "rawvideo", "-pixel_format", "rgba", "-video_size", $"{width}x{height}",
            "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-i", "pipe:0",
            "-an", "-vf", "vflip,scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
            "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
            "-c:v", "libx264", "-threads", "4", "-preset", "medium", "-crf", "15",
            "-movflags", "+faststart", "-f", "mp4", staging);

        async Task RunFfmpeg(string exe, bool stream, params string[] args)
        {
            var start = new ProcessStartInfo(exe)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe),
                RedirectStandardInput = stream,
                StandardInputEncoding = stream ? new UTF8Encoding(false) : null,
                RedirectStandardError = true
            };
            foreach (string arg in new[] {"-hide_banner", "-loglevel", "error", "-nostdin", "-n"})
                start.ArgumentList.Add(arg);
            foreach (string arg in args) start.ArgumentList.Add(arg);

            stop.Token.ThrowIfCancellationRequested();
            using var encoder = Process.Start(start);
            void Kill()
            {
                try { if (!encoder.HasExited) encoder.Kill(); }
                catch (Exception) { /* Already closed or exited between the checks. */ }
            }
            // CancelAsync can interrupt a blocked pipe write or the final MP4 pass.
            using var cancel = stop.Token.Register(Kill);
            try
            {
                var errors = encoder.StandardError.ReadToEndAsync();
                IOException pipeError = null;
                if (stream)
                {
                    var sink = encoder.StandardInput.BaseStream;
                    try
                    {
                        await foreach (var (frame, pcm) in queue.Reader.ReadAllAsync(stop.Token))
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            sink.Write(frame, 0, frame.Length);
                            free.Enqueue(frame);
                            WriteAudio(pcm);
                        }
                        encoder.StandardInput.Close();
                    }
                    catch (IOException ex) { pipeError = ex; }
                }
                await encoder.WaitForExitAsync(stop.Token);
                string detail = (await errors).Trim();
                if (encoder.ExitCode != 0 || pipeError != null)
                {
                    if (detail.Length == 0) detail = pipeError?.Message ?? $"exit {encoder.ExitCode}";
                    throw new InvalidDataException("FFmpeg • " + detail.Split('\n')[0]);
                }
            }
            finally
            {
                Kill();
                encoder.WaitForExit(3000);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Finished) stop.Dispose();
            else _ = Cancel();
        }

        async Task Cancel()
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await worker.ConfigureAwait(false);
            stop.Dispose();
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using RaidReplay;

// Optional integration test. Generates only solid-colour synthetic frames.
static class FilmExportChecks
{
    const int Width = 320, Height = 180;
    static string folder, ffmpeg, ffprobe, examples;

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
    }

    static byte[] Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        using var result = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(result);
        process.WaitForExit();
        Check(process.ExitCode == 0, program);
        return result.ToArray();
    }

    static void WaitFor(FilmExportWriter output)
    {
        Check(SpinWait.SpinUntil(() => output.Finished, 15000), "Encoder stalled");
    }

    static void Export(int fps, bool png, int width = Width, int height = Height, bool single = false,
                       bool audio = false, bool badAudio = false)
    {
        int frames = single ? 1 : fps;
        using var output = new FilmExportWriter(folder, folder, width, height, fps, frames, png, audio);
        int generated = 0;
        void Draw(byte[] raw)
        {
            int position = 4 * generated++;
            for (int p = 0; p < raw.Length; p += 4)
            {
                bool top = p >= raw.Length/2;
                bool marker = ((p / 4) % width - position) is >= 0 and < 4;
                raw[p] = top || marker ? (byte)180 : (byte)0;
                raw[p+1] = marker ? (byte)180 : (byte)0;
                raw[p+2] = !top || marker ? (byte)180 : (byte)0;
                if (p/4/width < 16)
                {
                    int band = p/4%width*8/width;
                    raw[p]=raw[p+1]=raw[p+2]=(byte)(band*8);
                }
                raw[p+3] = 0; // Opaque output even when camera alpha is zero.
            }
        }
        var timer = Stopwatch.StartNew();
        while (output.Written < frames && !output.Finished)
        {
            var pcm = audio && !badAudio ? new short[2 * 48000 / fps] : null;
            if (pcm != null && output.Written == fps/2) pcm[0] = short.MaxValue;
            if (!output.TryWrite(Draw, pcm)) Thread.Sleep(1);
            Check(timer.Elapsed.TotalSeconds < 30, "Encoder queue stalled");
        }
        WaitFor(output);
        Check(output.Error == null, output.Error);
        Check(badAudio == (output.Warning != null), output.Warning ?? "No warning on failed audio");
        Check(output.Written == frames && generated == frames && !output.TryWrite(Draw), "Wrong frame count");
        string path = output.OutputPath;
        bool audible = audio && !badAudio;
        if (png)
        {
            if (audible)
            {
                string wav = Path.Combine(path, "audio.wav");
                Check(new FileInfo(wav).Length == 44 + 48000 * 4, "WAV samples");
            }
            Check(Directory.GetFiles(path, "*.png").Length == frames, "PNG frame count");
            path = Path.Combine(path, "frame_%07d.png");
        }
        else
        {
            using var probe = JsonDocument.Parse(Run(ffprobe, "-v", "error", "-show_streams", "-of", "json", path));
            var streams = probe.RootElement.GetProperty("streams");
            var video = streams[0];
            string Value(string key) => video.GetProperty(key).ToString();
            Check(streams.GetArrayLength() == (audible ? 2 : 1) && Value("codec_name") == "h264" && Value("pix_fmt") == "yuv420p", "MP4 format");
            if (audible)
            {
                var sound = streams[1];
                Check(sound.GetProperty("codec_name").ToString() == "aac" &&
                      sound.GetProperty("channels").ToString() == "2" &&
                      sound.GetProperty("sample_rate").ToString() == "48000" &&
                      sound.GetProperty("duration").ToString() == "1.000000", "MP4 audio");
                var wave = Run(ffmpeg, "-v", "error", "-i", path, "-map", "0:a", "-f", "s16le", "pipe:1");
                int peak = 0;
                for (int i = 0; i < wave.Length; i += 4)
                    if (Math.Abs((int)BitConverter.ToInt16(wave, i)) > Math.Abs((int)BitConverter.ToInt16(wave, peak))) peak = i;
                Check(Math.Abs(peak / 4 - 24000) <= 1, "AAC impulse and video out of sync");
            }
            Check(Value("nb_frames") == frames.ToString() && Value("avg_frame_rate") == $"{fps}/1", "MP4 frame count or fps");
            Check(Value("width") == width.ToString() && Value("height") == height.ToString(), "MP4 size");
            Check(single || Value("duration") == "1.000000", "MP4 duration");
        }
        var decoded = Run(ffmpeg, "-v", "error", "-i", path, "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1");
        int stride = width * height * 3;
        Check(decoded.Length == frames * stride, "Decoded frame count or size");
        for (int i = 0; i < frames; i++)
        {
            int top = i*stride + (width * (height/4) + width - 8) * 3;
            int bottom = top + stride/2;
            int marker = i*stride + (width * (height/4) + i*4 + 2) * 3;
            int tolerance = png ? 0 : 6;
            for (int band=0; band<8; ++band)
            {
                int pixel=i*stride+((height-8)*width+(2*band+1)*width/16)*3;
                Check(Math.Abs(decoded[pixel]-band*8)<=(png ? 0 : 3),"Shadow ramp");
            }
            Check(Math.Abs(decoded[top] - 180) <= tolerance && decoded[top+2] <= tolerance &&
                  Math.Abs(decoded[bottom+2] - 180) <= tolerance && decoded[bottom] <= tolerance &&
                  Math.Abs(decoded[marker+1] - 180) <= tolerance,
                  $"Frame {i} out of order, upside down or wrong colours");
        }
        Console.WriteLine($"PASS • {(png ? "PNG" : "MP4")} {width}x{height}, {fps} fps, {frames} frames, decoded colours and orientation" +
                          (audible ? ", audio" : badAudio ? ", fallback on audio failure" : ""));
        if (examples != null)
        {
            string copy = Path.Combine(examples, Path.GetFileName(output.OutputPath));
            if (png) Directory.Move(output.OutputPath, copy);
            else File.Move(output.OutputPath, copy);
        }
        else if (png)
        {
            if (audible) File.Delete(Path.Combine(output.OutputPath, "audio.wav"));
            for (int i = 0; i < frames; i++) File.Delete(Path.Combine(output.OutputPath, $"frame_{i:D7}.png"));
            Directory.Delete(output.OutputPath);
        }
        else File.Delete(output.OutputPath);
    }

    static void Main(string[] args)
    {
        folder = Path.Combine(args[0], "Тест видео " + Guid.NewGuid().ToString("N"));
        ffmpeg = args[1];
        ffprobe = args[2];
        if (args.Length > 3 && bool.Parse(args[3]))
        {
            examples = Directory.CreateDirectory(Path.Combine(args[0], "examples-" + Guid.NewGuid().ToString("N")[..8])).FullName;
            Console.WriteLine(examples);
        }
        foreach (int fps in new[] {24, 30, 60}) Export(fps, false, audio:true);
        Export(60, false, 1920, 1080, true);
        Export(30, false, audio:true, badAudio:true);
        Export(60, false, 3840, 2160, true);
        string old = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", "");
            Export(30, true, audio:true);
            using var unavailable = new FilmExportWriter(folder, folder, Width, Height, 24, 10, false);
            WaitFor(unavailable);
            Check(unavailable.Error?.Contains("ffmpeg.exe") == true, "Missing FFmpeg not reported");
        }
        finally { Environment.SetEnvironmentVariable("PATH", old); }
        foreach (bool png in new[] {true, false})
        {
            using var cancelled = new FilmExportWriter(folder, folder, Width, Height, 60, 120, png, true);
            Check(cancelled.TryWrite(buffer => Array.Clear(buffer), new short[1600]), "First frame rejected");
            Thread.Sleep(150);
            cancelled.Dispose();
            WaitFor(cancelled);
            Check(!cancelled.TryWrite(buffer => Array.Clear(buffer)), "Cancelled writer accepted a frame");
        }
        using var failure = new FilmExportWriter(folder, folder, Width, Height, 30, 5, true);
        Check(!failure.TryWrite(buffer => throw new InvalidOperationException("capture")), "Read error swallowed");
        WaitFor(failure);
        Check(failure.Error == "capture", "Read error lost");
        Check(Directory.GetFileSystemEntries(folder).Length == 0, "Leftover temporary files");
        Directory.Delete(folder);
        Console.WriteLine("PASS • missing FFmpeg, read failure and cancellation of PNG/MP4 without leftover files");
    }
}

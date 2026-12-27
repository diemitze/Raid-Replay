using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RaidReplay
{
    // Local, ready to attach even if the client exits before the next Update.
    // Only pass known event labels and counters. Never copy a game log or Exception.Message.
    internal sealed class SupportReport
    {
        internal const string Current = "RaidReplay-report.txt", Previous = "RaidReplay-previous.txt";
        const int Limit = 256 * 1024;
        readonly object gate = new();
        readonly Queue<byte[]> recent = new();
        readonly byte[] header;
        readonly Action<Exception> onFailure;
        readonly string file;
        int size;
        string previous;
        int duplicates;
        public bool Available { get; private set; }

        public SupportReport(string directory, string version, string environment, Action<Exception> onFailure)
        {
            this.onFailure = onFailure;
            try
            {
                Directory.CreateDirectory(directory);
                file = Path.Combine(directory, Current);
                header = Encoding.UTF8.GetBytes($"Raid Replay {version} | {DateTime.UtcNow:O} | UTC\n{environment}\n");
                if (File.Exists(file))
                    File.Move(file, Path.Combine(directory, Previous), true);
                using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                output.Write(header);
                size = header.Length;
                Available = true;
            }
            catch (Exception ex) { Disable(ex); }
        }

        void Disable(Exception ex)
        {
            Available = false;
            try { onFailure?.Invoke(ex); } catch { /* Reporting cannot prevent plugin startup. */ }
        }

        // Build frames from metadata. Raw stack strings may contain full local paths.
        static string Trace(Exception error)
        {
            var result = new StringBuilder();
            for (int level = 0; error != null && level < 5; level++, error = error.InnerException)
            {
                result.Append($"\n  {error.GetType().FullName} [0x{error.HResult:X8}]");
                if (error is System.Text.Json.JsonException json)
                    result.Append($" JSON line={json.LineNumber} byte={json.BytePositionInLine}");
                if (error is RecordingSpaceException)
                    result.Append(" Recording disk below free space threshold (2 GiB)");
                if (error is FileNotFoundException missing)
                {
                    string name = Path.GetFileName(missing.FileName);
                    if (name is "frames.rr" or "models.rr" or "shots.rr" or "raid.json" or "effects.rr" or "doors.rr" or "grenades.rr")
                        result.Append(" Missing " + name);
                }
                var stack = new StackTrace(error, true);
                for (int i = 0; i < Math.Min(stack.FrameCount, 16); i++)
                {
                    var frame = stack.GetFrame(i);
                    var method = frame?.GetMethod();
                    if (method == null) continue;
                    result.Append($"\n    {method.DeclaringType?.FullName}.{method.Name}");
                    if (frame.GetFileLineNumber() > 0)
                        result.Append($" ({Path.GetFileName(frame.GetFileName())}:{frame.GetFileLineNumber()})");
                    else result.Append($" IL {frame.GetILOffset()}");
                }
            }
            return result.ToString();
        }

        public void Write(string label, Exception error = null)
        {
            lock (gate)
            {
                if (!Available) return;
                try
                {
                    string message = label.Replace('\r', ' ').Replace('\n', ' ');
                    if (error != null) message += Trace(error);
                    if (message.Length > 8192) message = message[..8192] + " ...";
                    // Bound repeated identical failures without losing their first occurrence.
                    if (message == previous)
                    {
                        duplicates++;
                        if ((duplicates & (duplicates - 1)) != 0) return;
                        message = $"[repeat +{duplicates}] " + message;
                    }
                    else { previous = message; duplicates = 0; }
                    var bytes = Encoding.UTF8.GetBytes($"{DateTime.UtcNow:HH:mm:ss.fff} {message}\n");
                    recent.Enqueue(bytes);
                    size += bytes.Length;
                    if (size > Limit)
                    {
                        while (size > Limit / 2 && recent.Count > 1) size -= recent.Dequeue().Length;
                        using var output = new FileStream(file, FileMode.Truncate, FileAccess.Write, FileShare.Read);
                        output.Write(header);
                        foreach (var entry in recent) output.Write(entry);
                    }
                    else
                    {
                        using var output = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read);
                        output.Write(bytes);
                    }
                }
                catch (Exception ex) { Disable(ex); }
            }
        }
    }
}

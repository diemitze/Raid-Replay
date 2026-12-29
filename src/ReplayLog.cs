using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace RaidReplay
{
    internal sealed class ReplayLog : ILogListener
    {
        internal readonly ManualLogSource Game;
        readonly SupportReport report;
        readonly string directory;

        internal string SptVersion { get; private set; } = "?";

        string RuntimeInfo()
        {
            string runtime = $".NET {Environment.Version} | build {typeof(Plugin).Module.ModuleVersionId:N}";
            try
            {
                var plugins = IL2CPPChainloader.Instance.Plugins;
                if (plugins.TryGetValue(Plugin.SptCoreId, out var core))
                    SptVersion = core.Metadata.Version.ToString();
                runtime += $" | SPT {SptVersion}";
                runtime += $" | EFT {FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath).FileVersion}";
                runtime += $" | Unity {UnityEngine.Application.unityVersion}";
                var be = typeof(ManualLogSource).Assembly;
                runtime += " | BepInEx " + (be.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? be.GetName().Version.ToString());
            }
            catch (Exception ex) { runtime += " | version check failed " + ex.GetType().Name; }
            return runtime;
        }

        internal ReplayLog(ManualLogSource source, string directory, string runtime = null)
        {
            Game = source;
            this.directory = directory;
            report = new SupportReport(directory, Plugin.Version, runtime ?? RuntimeInfo(),
                ex => Game.LogWarning("Raid Replay diagnostic file unavailable • " + ex.GetType().Name));
        }

        // Unity may issue warnings from a worker thread. Count only known symptoms
        // during replay. No game log text, file access or logging inside the callback.
        int disabledLod, multipleLod, layer, bundle, related;
        bool listening;
        public LogLevel LogLevelFilter => LogLevel.Warning | LogLevel.Error | LogLevel.Fatal;
        public void LogEvent(object sender, LogEventArgs args)
        {
            if (args.Source?.SourceName != "Unity" || args.Data is not string text) return;
            if (text.Contains("Attempting to force a LOD on a disabled LODGroup",StringComparison.Ordinal))
                Interlocked.Increment(ref disabledLod);
            else if (text.Contains("is registered with more than one LOD",StringComparison.Ordinal))
                Interlocked.Increment(ref multipleLod);
            else if (text.Contains("Invalid Layer Index",StringComparison.Ordinal))
                Interlocked.Increment(ref layer);
            else if (text.Contains("another AssetBundle with the same files",StringComparison.Ordinal))
                Interlocked.Increment(ref bundle);
            else if (text.Contains("RaidReplay.",StringComparison.Ordinal))
                Interlocked.Increment(ref related);
        }

        void WriteCounters()
        {
            int a=Interlocked.Exchange(ref disabledLod,0), b=Interlocked.Exchange(ref multipleLod,0);
            int c=Interlocked.Exchange(ref layer,0), d=Interlocked.Exchange(ref bundle,0), e=Interlocked.Exchange(ref related,0);
            if ((a|b|c|d|e)!=0)
                report.Write($"Unity during replay | disabledLOD={a} multipleLOD={b} invalidLayer={c} duplicateBundle={d} otherWithRaidReplay={e}");
        }
        internal void BeginReplay()
        {
            if (listening || !report.Available) return;
            try { Logger.Listeners.Add(this); listening=true; }
            catch (Exception ex) { report.Write("WARN Could not count Unity messages", ex); }
        }
        internal void EndReplay()
        {
            if (!listening) return;
            try { Logger.Listeners.Remove(this); listening=false; }
            catch (Exception ex) { report.Write("WARN Could not detach Unity counters", ex); }
            WriteCounters();
        }
        public void Dispose() => WriteCounters();
        internal void Note(string message)
        {
            if (listening) WriteCounters();
            report.Write(message);
        }
        internal void LogInfo(string message)
        {
            Note(message);
            Game.LogInfo(message);
        }
        internal void LogDebug(string message) => Game.LogDebug(message);

        // Call sites pass a controlled description separately from untrusted exception text.
        internal void LogWarning(string stage, Exception cause = null,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            report.Write($"WARN {Path.GetFileName(file)}:{line} {stage}", cause);
            Game.LogWarning(cause == null ? stage : stage + " • " + cause);
        }
        internal void LogError(string stage, Exception cause,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            if (listening) WriteCounters();
            report.Write($"ERROR {Path.GetFileName(file)}:{line} {stage}", cause);
            Game.LogError(stage + " • " + cause);
        }

        internal static string Map(string key) => ArchiveUI.MapName(key, true);

        internal bool ReportAvailable => report.Available;
        internal string ReportLabel => report.Available
            ? Language.Pick("Показать отчёт", "Show report")
            : Language.Pick("Отчёт недоступен", "Report unavailable");
        internal string Location => report.Available ? @"BepInEx\RaidReplay\" + SupportReport.Current : @"BepInEx\LogOutput.log";

        internal void ShowReport()
        {
            if (!report.Available) return;
            try
            {
                Note("Report requested");
                string path = Path.Combine(directory, SupportReport.Current);
                var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                {
                    UseShellExecute = false,
                    Arguments = "/select,\"" + path + "\""
                };
                using var process = Process.Start(start);
            }
            catch (Exception ex) { LogWarning("Open report folder", ex); }
        }
    }
}

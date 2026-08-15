using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CapCutRichPresence;

internal sealed class ExportProbeRecorder : IDisposable
{
    private readonly object _sync = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Dictionary<string, FileEventInfo> _pendingFileEvents =
        new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;
    private Task? _worker;
    private StreamWriter? _writer;
    private HashSet<int> _previousProcessIds = new();
    private DateTimeOffset _startedAt;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
                return _cts is not null;
        }
    }

    public string? CurrentLogPath { get; private set; }

    public string Start(
        IEnumerable<string> draftRoots)
    {
        lock (_sync)
        {
            if (_cts is not null)
                return CurrentLogPath!;

            Directory.CreateDirectory(
                AppConfig.ConfigDirectory);

            CurrentLogPath =
                Path.Combine(
                    AppConfig.ConfigDirectory,
                    $"capcut-export-probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt");

            _writer =
                new StreamWriter(
                    new FileStream(
                        CurrentLogPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.Read),
                    Encoding.UTF8)
                {
                    AutoFlush = true
                };

            _cts = new CancellationTokenSource();
            _startedAt = DateTimeOffset.Now;

            WriteHeader(draftRoots);

            StartWatchers(draftRoots);

            _previousProcessIds =
                GetInterestingProcesses()
                    .Select(x => x.Id)
                    .ToHashSet();

            _worker =
                Task.Run(
                    () => RunAsync(_cts.Token));

            return CurrentLogPath;
        }
    }

    public async Task<string?> StopAsync()
    {
        CancellationTokenSource? cts;
        Task? worker;

        lock (_sync)
        {
            cts = _cts;
            worker = _worker;

            if (cts is null)
                return CurrentLogPath;

            _cts = null;
            _worker = null;
        }

        cts.Cancel();

        if (worker is not null)
        {
            try
            {
                await worker;
            }
            catch (OperationCanceledException)
            {
            }
        }

        StopWatchers();

        lock (_sync)
        {
            try
            {
                _writer?.WriteLine();
                _writer?.WriteLine(
                    $"=== PROBE STOPPED {DateTimeOffset.Now:O} ===");
                _writer?.Flush();
                _writer?.Dispose();
            }
            catch
            {
            }

            _writer = null;
        }

        cts.Dispose();
        return CurrentLogPath;
    }

    private async Task RunAsync(
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                CaptureSnapshot();
            }
            catch (Exception ex)
            {
                WriteLine(
                    $"[probe-error] {DateTimeOffset.Now:O} {ex}");
            }

            await Task.Delay(
                500,
                cancellationToken);
        }
    }

    private void CaptureSnapshot()
    {
        var now = DateTimeOffset.Now;
        var processes = GetInterestingProcesses();

        try
        {
            var processIds =
                processes
                    .Select(x => x.Id)
                    .ToHashSet();

            var newProcesses =
                processes
                    .Where(x =>
                        !_previousProcessIds.Contains(
                            x.Id))
                    .ToList();

            var goneProcessIds =
                _previousProcessIds
                    .Where(x =>
                        !processIds.Contains(x))
                    .ToArray();

            var windows =
                WindowEnumerator
                    .EnumerateVisibleWindows()
                    .Where(w =>
                        processIds.Contains(
                            w.ProcessId))
                    .ToList();

            var fileEvents =
                DrainFileEvents();

            var keywordWindows =
                windows
                    .Where(w =>
                        ContainsExportKeyword(
                            w.Title))
                    .ToList();

            var keywordProcesses =
                processes
                    .Where(p =>
                        ContainsExportKeyword(
                            SafeProcessName(p)))
                    .ToList();

            // Do not spam the file when nothing changed. A heartbeat is
            // still written every ~5 seconds.
            var elapsed =
                now - _startedAt;

            var heartbeat =
                ((int)elapsed.TotalMilliseconds %
                    5000) < 600;

            if (newProcesses.Count == 0 &&
                goneProcessIds.Length == 0 &&
                fileEvents.Count == 0 &&
                keywordWindows.Count == 0 &&
                keywordProcesses.Count == 0 &&
                !heartbeat)
            {
                _previousProcessIds = processIds;
                return;
            }

            var sb = new StringBuilder();

            sb.AppendLine();
            sb.AppendLine(
                $"--- SNAPSHOT {now:O} ---");

            var capCut =
                CapCutProcessDetector.Detect();

            sb.AppendLine(
                $"CapCut: running={capCut.IsRunning} pid={capCut.ProcessId?.ToString() ?? "none"}");

            if (newProcesses.Count > 0)
            {
                sb.AppendLine("NEW PROCESSES:");

                foreach (var process in
                         newProcesses)
                {
                    sb.AppendLine(
                        $"  pid={process.Id} " +
                        $"name={SafeProcessName(process)} " +
                        $"path={SafeProcessPath(process)} " +
                        $"started={SafeStartTime(process)}");
                }
            }

            if (goneProcessIds.Length > 0)
            {
                sb.AppendLine(
                    "ENDED PROCESS IDS: " +
                    string.Join(", ", goneProcessIds));
            }

            sb.AppendLine("INTERESTING PROCESSES:");

            foreach (var process in processes)
            {
                sb.AppendLine(
                    $"  pid={process.Id} " +
                    $"name={SafeProcessName(process)} " +
                    $"cpu={SafeTotalCpu(process)} " +
                    $"workingSet={SafeWorkingSet(process)}");
            }

            sb.AppendLine("VISIBLE WINDOWS:");

            if (windows.Count == 0)
            {
                sb.AppendLine("  (none)");
            }
            else
            {
                foreach (var window in windows)
                {
                    sb.AppendLine(
                        $"  pid={window.ProcessId} " +
                        $"title=\"{Sanitize(window.Title)}\" " +
                        $"class=\"{Sanitize(window.ClassName)}\"");
                }
            }

            if (keywordWindows.Count > 0)
            {
                sb.AppendLine(
                    "*** EXPORT KEYWORD WINDOW DETECTED ***");
            }

            if (keywordProcesses.Count > 0)
            {
                sb.AppendLine(
                    "*** EXPORT KEYWORD PROCESS DETECTED ***");
            }

            if (fileEvents.Count > 0)
            {
                sb.AppendLine("FILES CHANGED:");

                foreach (var e in fileEvents
                             .OrderBy(x => x.Timestamp)
                             .TakeLast(150))
                {
                    sb.AppendLine(
                        $"  {e.Timestamp:O} " +
                        $"{e.ChangeType} " +
                        $"size={SafeFileSize(e.Path)} " +
                        $"path={e.Path}");
                }
            }

            WriteLine(sb.ToString());

            _previousProcessIds = processIds;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private void WriteHeader(
        IEnumerable<string> draftRoots)
    {
        var sb = new StringBuilder();

        sb.AppendLine(
            "CapCut Rich Presence v0.6 - Export Probe");
        sb.AppendLine(
            $"Started: {_startedAt:O}");
        sb.AppendLine(
            $"OS: {Environment.OSVersion}");
        sb.AppendLine(
            $"App path: {Environment.ProcessPath}");

        sb.AppendLine();
        sb.AppendLine("WATCH ROOTS:");

        foreach (var root in
                 GetWatchRoots(draftRoots))
        {
            sb.AppendLine(
                $"  {(Directory.Exists(root) ? "[OK]" : "[MISSING]")} {root}");
        }

        sb.AppendLine();
        sb.AppendLine(
            "Instructions: start this probe BEFORE clicking Export in CapCut, " +
            "let export run for at least 10 seconds, then stop the probe.");

        WriteLine(sb.ToString());
    }

    private void StartWatchers(
        IEnumerable<string> draftRoots)
    {
        StopWatchers();

        foreach (var root in
                 GetWatchRoots(draftRoots)
                     .Distinct(
                         StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            try
            {
                var watcher =
                    new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter =
                            NotifyFilters.FileName |
                            NotifyFilters.DirectoryName |
                            NotifyFilters.LastWrite |
                            NotifyFilters.Size,
                        EnableRaisingEvents = true
                    };

                watcher.Changed += OnFileEvent;
                watcher.Created += OnFileEvent;
                watcher.Deleted += OnFileEvent;
                watcher.Renamed += OnRenamed;

                _watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                WriteLine(
                    $"[watcher-error] root={root} error={ex.Message}");
            }
        }
    }

    private IEnumerable<string> GetWatchRoots(
        IEnumerable<string> draftRoots)
    {
        var localAppData =
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);

        if (!string.IsNullOrWhiteSpace(
                localAppData))
        {
            yield return Path.Combine(
                localAppData,
                "CapCut");
        }

        foreach (var root in draftRoots)
        {
            if (!string.IsNullOrWhiteSpace(root))
                yield return root;
        }

        var temp =
            Path.GetTempPath();

        if (!string.IsNullOrWhiteSpace(temp))
        {
            var capCutTemp =
                Path.Combine(temp, "CapCut");

            if (Directory.Exists(capCutTemp))
                yield return capCutTemp;
        }
    }

    private void OnFileEvent(
        object sender,
        FileSystemEventArgs e)
    {
        AddFileEvent(
            e.FullPath,
            e.ChangeType.ToString());
    }

    private void OnRenamed(
        object sender,
        RenamedEventArgs e)
    {
        AddFileEvent(
            e.FullPath,
            $"Renamed from {e.OldFullPath}");
    }

    private void AddFileEvent(
        string path,
        string changeType)
    {
        lock (_sync)
        {
            _pendingFileEvents[path] =
                new FileEventInfo(
                    DateTimeOffset.Now,
                    path,
                    changeType);
        }
    }

    private List<FileEventInfo>
        DrainFileEvents()
    {
        lock (_sync)
        {
            var result =
                _pendingFileEvents
                    .Values
                    .ToList();

            _pendingFileEvents.Clear();

            return result;
        }
    }

    private static List<Process>
        GetInterestingProcesses()
    {
        var result =
            new List<Process>();

        foreach (var process in
                 Process.GetProcesses())
        {
            try
            {
                var name =
                    process.ProcessName;

                if (IsInterestingProcessName(
                        name))
                {
                    result.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }
            catch
            {
                process.Dispose();
            }
        }

        return result;
    }

    private static bool IsInterestingProcessName(
        string name)
    {
        var n = name.ToLowerInvariant();

        return n.Contains("capcut") ||
               n.Contains("ffmpeg") ||
               n.Contains("encoder") ||
               n.Contains("render") ||
               n.Contains("media") ||
               n.Contains("video") ||
               n.Contains("hevc") ||
               n.Contains("h264") ||
               n.Contains("h265");
    }

    private static bool ContainsExportKeyword(
        string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var v = value.ToLowerInvariant();

        return v.Contains("export") ||
               v.Contains("exporting") ||
               v.Contains("exportando") ||
               v.Contains("exportación") ||
               v.Contains("exportacion") ||
               v.Contains("rendering") ||
               v.Contains("renderizando");
    }

    private static string SafeProcessName(
        Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch
        {
            return "(unknown)";
        }
    }

    private static string SafeProcessPath(
        Process process)
    {
        try
        {
            return process.MainModule?
                       .FileName
                   ?? "(unknown)";
        }
        catch
        {
            return "(access denied)";
        }
    }

    private static string SafeStartTime(
        Process process)
    {
        try
        {
            return process.StartTime
                .ToString("O");
        }
        catch
        {
            return "(unknown)";
        }
    }

    private static string SafeTotalCpu(
        Process process)
    {
        try
        {
            return process.TotalProcessorTime
                .TotalSeconds
                .ToString("0.000") + "s";
        }
        catch
        {
            return "(unknown)";
        }
    }

    private static string SafeWorkingSet(
        Process process)
    {
        try
        {
            return
                (process.WorkingSet64 /
                 1024d /
                 1024d)
                .ToString("0.0") + "MB";
        }
        catch
        {
            return "(unknown)";
        }
    }

    private static string SafeFileSize(
        string path)
    {
        try
        {
            if (!File.Exists(path))
                return "(missing)";

            return new FileInfo(path)
                .Length
                .ToString();
        }
        catch
        {
            return "(unknown)";
        }
    }

    private static string Sanitize(
        string value)
    {
        return value
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();
    }

    private void WriteLine(
        string text)
    {
        lock (_sync)
        {
            try
            {
                _writer?.WriteLine(text);
            }
            catch
            {
            }
        }
    }

    private void StopWatchers()
    {
        foreach (var watcher in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch
            {
            }
        }

        _watchers.Clear();
    }

    public void Dispose()
    {
        try
        {
            StopAsync()
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
        }
    }

    private sealed record FileEventInfo(
        DateTimeOffset Timestamp,
        string Path,
        string ChangeType);

    private static class WindowEnumerator
    {
        internal sealed record WindowInfo(
            int ProcessId,
            string Title,
            string ClassName);

        public static List<WindowInfo>
            EnumerateVisibleWindows()
        {
            var result =
                new List<WindowInfo>();

            NativeMethods.EnumWindows(
                (hWnd, _) =>
                {
                    if (!NativeMethods
                            .IsWindowVisible(hWnd))
                    {
                        return true;
                    }

                    NativeMethods
                        .GetWindowThreadProcessId(
                            hWnd,
                            out var pid);

                    if (pid == 0)
                        return true;

                    var title =
                        GetWindowText(hWnd);

                    var className =
                        GetWindowClass(hWnd);

                    result.Add(
                        new WindowInfo(
                            (int)pid,
                            title,
                            className));

                    return true;
                },
                IntPtr.Zero);

            return result;
        }

        private static string GetWindowText(
            IntPtr hWnd)
        {
            var length =
                NativeMethods
                    .GetWindowTextLength(
                        hWnd);

            var sb =
                new StringBuilder(
                    Math.Max(
                        length + 1,
                        256));

            NativeMethods.GetWindowText(
                hWnd,
                sb,
                sb.Capacity);

            return sb.ToString();
        }

        private static string GetWindowClass(
            IntPtr hWnd)
        {
            var sb =
                new StringBuilder(256);

            NativeMethods.GetClassName(
                hWnd,
                sb,
                sb.Capacity);

            return sb.ToString();
        }

        private static class NativeMethods
        {
            internal delegate bool
                EnumWindowsProc(
                    IntPtr hWnd,
                    IntPtr lParam);

            [DllImport("user32.dll")]
            [return: MarshalAs(
                UnmanagedType.Bool)]
            internal static extern bool
                EnumWindows(
                    EnumWindowsProc callback,
                    IntPtr lParam);

            [DllImport("user32.dll")]
            [return: MarshalAs(
                UnmanagedType.Bool)]
            internal static extern bool
                IsWindowVisible(
                    IntPtr hWnd);

            [DllImport("user32.dll")]
            internal static extern uint
                GetWindowThreadProcessId(
                    IntPtr hWnd,
                    out uint processId);

            [DllImport(
                "user32.dll",
                CharSet = CharSet.Unicode)]
            internal static extern int
                GetWindowText(
                    IntPtr hWnd,
                    StringBuilder text,
                    int maxCount);

            [DllImport(
                "user32.dll",
                CharSet = CharSet.Unicode)]
            internal static extern int
                GetWindowTextLength(
                    IntPtr hWnd);

            [DllImport(
                "user32.dll",
                CharSet = CharSet.Unicode)]
            internal static extern int
                GetClassName(
                    IntPtr hWnd,
                    StringBuilder className,
                    int maxCount);
        }
    }
}

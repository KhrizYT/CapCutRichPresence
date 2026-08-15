using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CapCutRichPresence;

internal sealed record DraftProject(
    string Name,
    string FolderPath,
    DateTimeOffset LastActivity,
    DateTimeOffset? ObservedAt,
    string DetectionReason);

internal sealed class DraftProjectDetector : IDisposable
{
    private static readonly string[] SignalFiles =
    {
        "draft_content.json",
        "draft_meta_info.json",
        "draft_info.json",
        "template-2.tmp"
    };

    private static readonly HashSet<string> IgnoredDirectoryNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".recycle_bin",
            "$RECYCLE.BIN",
            "System Volume Information",
            ".cloud_cache",
            "cloud_cache",
            ".cache",
            "cache",
            "Cache",
            "Temp",
            "temp",
            "tmp"
        };

    private readonly List<string> _configuredRoots;
    private readonly List<FileSystemWatcher> _watchers = new();

    private readonly ConcurrentDictionary<string, DateTimeOffset>
        _observedActivity =
            new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, DateTimeOffset>
        _suppressedProjects =
            new(StringComparer.OrdinalIgnoreCase);

    // Snapshot of every draft's activity at the moment this CapCut desktop
    // session begins. Old timestamps from the previous CapCut run must never
    // make Home look like an active editor.
    private readonly Dictionary<string, DateTimeOffset>
        _sessionBaselineActivity =
            new(StringComparer.OrdinalIgnoreCase);

    private readonly object _rootsLock = new();
    private List<string> _resolvedRoots = new();

    private DateTimeOffset? _sessionStartedAt;
    private DraftProject? _lastDetected;

    // Restart Manager is only allowed to clear a project after it has
    // positively demonstrated that CapCut holds files from that draft.
    private bool _fileUsageSignalValidated;
    private int _consecutiveNotInUsePolls;
    private FileUsageProbeResult? _lastUsageProbe;
    private string? _lastUsageProjectPath;

    private const int CloseConfirmPolls = 3;

    public DraftProjectDetector(
        IEnumerable<string>? configuredRoots)
    {
        _configuredRoots =
            configuredRoots?
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList()
            ?? new List<string>();

        RefreshRootsAndWatchers();
    }

    public IReadOnlyList<string> Roots
    {
        get
        {
            lock (_rootsLock)
                return _resolvedRoots.ToList();
        }
    }

    public void BeginSession(
        DateTimeOffset? capCutStartedAt)
    {
        // IMPORTANT:
        // Use the moment OUR detector sees this CapCut window, rather than
        // trusting the process start time. CapCut can create processes before
        // the Home window is fully ready, and old draft timestamps from that
        // interval must not be treated as a newly opened project.
        _sessionStartedAt =
            DateTimeOffset.Now;

        _observedActivity.Clear();
        _suppressedProjects.Clear();
        _sessionBaselineActivity.Clear();
        _lastDetected = null;

        ResetFileUsageState();

        RefreshRootsAndWatchers();
        CaptureSessionBaseline();
    }

    public void EndSession()
    {
        _sessionStartedAt = null;
        _observedActivity.Clear();
        _suppressedProjects.Clear();
        _sessionBaselineActivity.Clear();
        _lastDetected = null;

        ResetFileUsageState();
    }

    public DraftProject? DetectActiveProject(
        DateTimeOffset? capCutStartedAt,
        int? capCutProcessId = null)
    {
        // First: verify whether the currently selected draft is still
        // actually being used by CapCut. This is the new v0.5 signal.
        if (_lastDetected is not null &&
            capCutProcessId is not null)
        {
            var usage =
                ProbeProjectUsage(
                    _lastDetected,
                    capCutProcessId.Value);

            if (usage.Success &&
                usage.IsUsedByProcess(
                    capCutProcessId))
            {
                _fileUsageSignalValidated = true;
                _consecutiveNotInUsePolls = 0;
            }
            else if (usage.Success &&
                     _fileUsageSignalValidated)
            {
                _consecutiveNotInUsePolls++;

                if (_consecutiveNotInUsePolls >=
                    CloseConfirmPolls)
                {
                    SuppressUntilNewActivity(
                        _lastDetected.FolderPath);

                    _lastDetected = null;
                    ResetFileUsageState(
                        preserveLastProbe: true);

                    // We intentionally continue below. If another
                    // project already received NEW activity, it can
                    // be selected immediately; otherwise this returns
                    // null and Discord shows Browsing projects.
                }
            }
        }

        var candidates =
            EnumerateCandidates()
                .OrderByDescending(
                    x => x.LastActivity)
                .ToList();

        if (candidates.Count == 0)
            return _lastDetected;

        var observed =
            candidates
                .Where(
                    x => IsNewObservedActivity(
                        x))
                .OrderByDescending(
                    x => x.ObservedAt)
                .FirstOrDefault();

        if (observed is not null)
        {
            if (!string.Equals(
                    _lastDetected?.FolderPath,
                    observed.FolderPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                ResetFileUsageState();
            }

            _lastDetected = observed;
            return observed;
        }

        if (_lastDetected is not null)
            return _lastDetected;

        // Fast-open path: if CapCut already has one of the most-recent
        // draft files open, we can identify the project without waiting
        // for a filesystem write event.
        if (capCutProcessId is not null)
        {
            var openByHandle =
                FindProjectUsedByCapCut(
                    candidates,
                    capCutProcessId.Value);

            if (openByHandle is not null)
            {
                _lastDetected = openByHandle;
                return _lastDetected;
            }
        }

        // Final fallback: only accept filesystem activity that is NEWER than
        // the snapshot captured when this CapCut session began.
        //
        // The previous implementation accepted anything modified within the
        // last 3 minutes. That caused the last project from the previous
        // CapCut run to reappear immediately on the Home screen.
        var changedThisSession =
            candidates
                .Where(
                    x =>
                        !IsSuppressedWithoutNewActivity(x) &&
                        HasChangedSinceSessionBaseline(x))
                .OrderByDescending(
                    x => x.LastActivity)
                .FirstOrDefault();

        if (changedThisSession is not null)
        {
            _lastDetected =
                changedThisSession with
                {
                    DetectionReason =
                        "new-draft-activity-this-session"
                };

            ResetFileUsageState();

            return _lastDetected;
        }

        // No watcher event, no Restart Manager file handle, and no draft
        // activity newer than the session baseline = CapCut Home.
        return null;
    }

    public string BuildDiagnosticText(
        DateTimeOffset? capCutStartedAt,
        int? capCutProcessId = null)
    {
        var sb = new StringBuilder();

        sb.AppendLine(
            "CapCut Rich Presence v0.5 - Draft + Restart Manager diagnostic");

        sb.AppendLine(
            $"Generated: {DateTimeOffset.Now:O}");

        sb.AppendLine(
            $"CapCut PID: {capCutProcessId?.ToString() ?? "(unknown)"}");

        sb.AppendLine(
            $"CapCut start: " +
            $"{capCutStartedAt?.ToString("O") ?? "(unknown)"}");

        sb.AppendLine(
            $"Session start: " +
            $"{_sessionStartedAt?.ToString("O") ?? "(none)"}");

        sb.AppendLine(
            $"Session baseline projects: {_sessionBaselineActivity.Count}");

        sb.AppendLine();
        sb.AppendLine("Draft roots:");

        foreach (var root in Roots)
        {
            sb.AppendLine(
                $"  {(Directory.Exists(root) ? "[OK]" : "[MISSING]")} {root}");
        }

        sb.AppendLine();
        sb.AppendLine("Project candidates:");

        var candidates =
            EnumerateCandidates()
                .OrderByDescending(
                    x => x.LastActivity)
                .Take(50)
                .ToList();

        if (candidates.Count == 0)
        {
            sb.AppendLine(
                "  (no projects found)");
        }
        else
        {
            foreach (var project in candidates)
            {
                var suppressed =
                    IsSuppressedWithoutNewActivity(
                        project)
                        ? "yes"
                        : "no";

                sb.AppendLine(
                    $"  {project.Name} | " +
                    $"activity={project.LastActivity:O} | " +
                    $"observed={project.ObservedAt?.ToString("O") ?? "no"} | " +
                    $"suppressed={suppressed} | " +
                    $"reason={project.DetectionReason} | " +
                    $"path={project.FolderPath}");
            }
        }

        var selected =
            DetectActiveProject(
                capCutStartedAt,
                capCutProcessId);

        sb.AppendLine();
        sb.AppendLine(
            $"Selected project: {selected?.Name ?? "(none)"}");

        sb.AppendLine(
            $"Selected path: {selected?.FolderPath ?? "(none)"}");

        sb.AppendLine(
            $"Selected reason: {selected?.DetectionReason ?? "(none)"}");

        sb.AppendLine();
        sb.AppendLine("Restart Manager signal:");

        sb.AppendLine(
            $"  validated this project/session: {_fileUsageSignalValidated}");

        sb.AppendLine(
            $"  consecutive not-in-use polls: {_consecutiveNotInUsePolls}/{CloseConfirmPolls}");

        sb.AppendLine(
            $"  last probed project: {_lastUsageProjectPath ?? "(none)"}");

        if (_lastUsageProbe is null &&
            selected is not null &&
            capCutProcessId is not null)
        {
            ProbeProjectUsage(
                selected,
                capCutProcessId.Value);
        }

        if (_lastUsageProbe is null)
        {
            sb.AppendLine(
                "  last probe: (none)");
        }
        else
        {
            sb.AppendLine(
                $"  probe success: {_lastUsageProbe.Success}");

            sb.AppendLine(
                $"  CapCut is using files: " +
                $"{_lastUsageProbe.IsUsedByProcess(capCutProcessId)}");

            sb.AppendLine(
                $"  process IDs: " +
                $"{(_lastUsageProbe.ProcessIds.Count == 0 ? "(none)" : string.Join(", ", _lastUsageProbe.ProcessIds))}");

            sb.AppendLine(
                $"  process names: " +
                $"{(_lastUsageProbe.ProcessNames.Count == 0 ? "(none)" : string.Join(", ", _lastUsageProbe.ProcessNames))}");

            sb.AppendLine(
                $"  error: {_lastUsageProbe.Error ?? "(none)"}");

            sb.AppendLine(
                "  files checked:");

            foreach (var file in
                     _lastUsageProbe.FilesChecked)
            {
                sb.AppendLine(
                    $"    {file}");
            }
        }

        return sb.ToString();
    }

    private DraftProject? FindProjectUsedByCapCut(
        IReadOnlyList<DraftProject> candidates,
        int capCutProcessId)
    {
        // Limit probing to the freshest candidates to keep each poll quick.
        foreach (var candidate in
                 candidates
                     .Where(x => !IsSuppressedWithoutNewActivity(x))
                     .OrderByDescending(x => x.LastActivity)
                     .Take(4))
        {
            var files =
                GetProbeFiles(
                    candidate.FolderPath);

            var usage =
                RestartManagerFileUsage.Probe(
                    files);

            if (!usage.Success)
                continue;

            if (!usage.IsUsedByProcess(
                    capCutProcessId))
            {
                continue;
            }

            _lastUsageProbe = usage;
            _lastUsageProjectPath =
                candidate.FolderPath;

            _fileUsageSignalValidated = true;
            _consecutiveNotInUsePolls = 0;

            return candidate with
            {
                DetectionReason =
                    "restart-manager-open-files"
            };
        }

        return null;
    }

    private void CaptureSessionBaseline()
    {
        _sessionBaselineActivity.Clear();

        foreach (var project in
                 EnumerateCandidates())
        {
            _sessionBaselineActivity[
                project.FolderPath] =
                project.LastActivity;
        }
    }

    private bool HasChangedSinceSessionBaseline(
        DraftProject project)
    {
        // A project/folder that did not exist at session start is new.
        if (!_sessionBaselineActivity.TryGetValue(
                project.FolderPath,
                out var baseline))
        {
            return true;
        }

        // Small tolerance avoids filesystem timestamp jitter.
        return project.LastActivity >
               baseline.AddMilliseconds(100);
    }

    private FileUsageProbeResult ProbeProjectUsage(
        DraftProject project,
        int capCutProcessId)
    {
        var files =
            GetProbeFiles(
                project.FolderPath);

        var result =
            RestartManagerFileUsage.Probe(
                files);

        _lastUsageProbe = result;
        _lastUsageProjectPath =
            project.FolderPath;

        return result;
    }

    private static IEnumerable<string>
        GetProbeFiles(string projectDir)
    {
        var result =
            new List<string>();

        foreach (var signalFile in SignalFiles)
        {
            var path =
                Path.Combine(
                    projectDir,
                    signalFile);

            if (File.Exists(path))
                result.Add(path);
        }

        // CapCut builds change over time. Add a small set of the most
        // recently modified top-level files so the close detector is
        // not tied to one exact draft file name.
        try
        {
            result.AddRange(
                Directory
                    .EnumerateFiles(
                        projectDir,
                        "*",
                        SearchOption.TopDirectoryOnly)
                    .OrderByDescending(
                        SafeLastWriteUtc)
                    .Take(16));
        }
        catch
        {
        }

        return result
            .Distinct(
                StringComparer.OrdinalIgnoreCase)
            .Take(24);
    }

    private static DateTime SafeLastWriteUtc(
        string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(
                path);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private void SuppressUntilNewActivity(
        string projectPath)
    {
        _suppressedProjects[
            projectPath] =
            DateTimeOffset.Now;
    }

    private bool IsNewObservedActivity(
        DraftProject project)
    {
        if (project.ObservedAt is null)
            return false;

        if (!_suppressedProjects
                .TryGetValue(
                    project.FolderPath,
                    out var cutoff))
        {
            return true;
        }

        return project.ObservedAt.Value >
               cutoff;
    }

    private bool IsSuppressedWithoutNewActivity(
        DraftProject project)
    {
        if (!_suppressedProjects
                .TryGetValue(
                    project.FolderPath,
                    out var cutoff))
        {
            return false;
        }

        return project.ObservedAt is null ||
               project.ObservedAt.Value <=
               cutoff;
    }

    private void ResetFileUsageState(
        bool preserveLastProbe = false)
    {
        _fileUsageSignalValidated = false;
        _consecutiveNotInUsePolls = 0;

        if (!preserveLastProbe)
        {
            _lastUsageProbe = null;
            _lastUsageProjectPath = null;
        }
    }

    private IEnumerable<DraftProject>
        EnumerateCandidates()
    {
        foreach (var root in Roots)
        {
            if (!Directory.Exists(root))
                continue;

            IEnumerable<string> directories;

            try
            {
                directories =
                    Directory.EnumerateDirectories(
                        root,
                        "*",
                        SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var dir in directories)
            {
                var directoryName =
                    Path.GetFileName(
                        dir.TrimEnd(
                            Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar));

                if (ShouldIgnoreDirectoryName(
                        directoryName))
                {
                    continue;
                }

                DraftProject? candidate = null;

                try
                {
                    var lastActivity =
                        GetLastActivity(dir);

                    var name =
                        TryReadDraftName(dir)
                        ?? directoryName;

                    var observed =
                        _observedActivity
                            .TryGetValue(
                                dir,
                                out var observedAt)
                            ? observedAt
                            : (DateTimeOffset?)null;

                    candidate =
                        new DraftProject(
                            name,
                            dir,
                            lastActivity,
                            observed,
                            observed is not null
                                ? "filesystem-watcher"
                                : "latest-draft-files");
                }
                catch
                {
                }

                if (candidate is not null)
                    yield return candidate;
            }
        }
    }

    private DateTimeOffset GetLastActivity(
        string projectDir)
    {
        var latest =
            new DateTimeOffset(
                Directory.GetLastWriteTimeUtc(
                    projectDir),
                TimeSpan.Zero);

        foreach (var fileName in SignalFiles)
        {
            var file =
                Path.Combine(
                    projectDir,
                    fileName);

            if (!File.Exists(file))
                continue;

            var write =
                new DateTimeOffset(
                    File.GetLastWriteTimeUtc(
                        file),
                    TimeSpan.Zero);

            if (write > latest)
                latest = write;
        }

        if (_observedActivity.TryGetValue(
                projectDir,
                out var observed) &&
            observed > latest)
        {
            latest = observed;
        }

        return latest;
    }

    private static string? TryReadDraftName(
        string projectDir)
    {
        foreach (var fileName in new[]
                 {
                     "draft_meta_info.json",
                     "draft_info.json"
                 })
        {
            var path =
                Path.Combine(
                    projectDir,
                    fileName);

            if (!File.Exists(path))
                continue;

            try
            {
                using var stream =
                    new FileStream(
                        path,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite |
                        FileShare.Delete);

                using var json =
                    JsonDocument.Parse(stream);

                var found =
                    FindStringProperty(
                        json.RootElement,
                        new[]
                        {
                            "draft_name",
                            "draftName"
                        },
                        maxDepth: 3);

                if (!string.IsNullOrWhiteSpace(
                        found))
                {
                    return found.Trim();
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static string? FindStringProperty(
        JsonElement element,
        IReadOnlyCollection<string> names,
        int maxDepth,
        int depth = 0)
    {
        if (depth > maxDepth)
            return null;

        if (element.ValueKind ==
            JsonValueKind.Object)
        {
            foreach (var property in
                     element.EnumerateObject())
            {
                if (names.Contains(
                        property.Name,
                        StringComparer.OrdinalIgnoreCase) &&
                    property.Value.ValueKind ==
                    JsonValueKind.String)
                {
                    return property.Value.GetString();
                }
            }

            foreach (var property in
                     element.EnumerateObject())
            {
                var result =
                    FindStringProperty(
                        property.Value,
                        names,
                        maxDepth,
                        depth + 1);

                if (!string.IsNullOrWhiteSpace(
                        result))
                {
                    return result;
                }
            }
        }
        else if (element.ValueKind ==
                 JsonValueKind.Array)
        {
            foreach (var child in
                     element.EnumerateArray())
            {
                var result =
                    FindStringProperty(
                        child,
                        names,
                        maxDepth,
                        depth + 1);

                if (!string.IsNullOrWhiteSpace(
                        result))
                {
                    return result;
                }
            }
        }

        return null;
    }

    private void RefreshRootsAndWatchers()
    {
        var resolved =
            ResolveRoots(
                _configuredRoots)
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

        lock (_rootsLock)
        {
            _resolvedRoots = resolved;
        }

        foreach (var watcher in
                 _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents =
                    false;

                watcher.Dispose();
            }
            catch
            {
            }
        }

        _watchers.Clear();

        foreach (var root in resolved)
        {
            if (!Directory.Exists(root))
                continue;

            try
            {
                var watcher =
                    new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories =
                            true,

                        NotifyFilter =
                            NotifyFilters.FileName |
                            NotifyFilters.DirectoryName |
                            NotifyFilters.LastWrite |
                            NotifyFilters.Size,

                        EnableRaisingEvents = true
                    };

                watcher.Changed +=
                    OnFileActivity;

                watcher.Created +=
                    OnFileActivity;

                watcher.Deleted +=
                    OnFileActivity;

                watcher.Renamed +=
                    OnRenamed;

                _watchers.Add(watcher);
            }
            catch
            {
            }
        }
    }

    private void OnFileActivity(
        object sender,
        FileSystemEventArgs e)
    {
        if (sender is not
            FileSystemWatcher watcher)
        {
            return;
        }

        MarkProjectActivity(
            watcher.Path,
            e.FullPath);
    }

    private void OnRenamed(
        object sender,
        RenamedEventArgs e)
    {
        if (sender is not
            FileSystemWatcher watcher)
        {
            return;
        }

        MarkProjectActivity(
            watcher.Path,
            e.FullPath);
    }

    private void MarkProjectActivity(
        string root,
        string changedPath)
    {
        try
        {
            var relative =
                Path.GetRelativePath(
                    root,
                    changedPath);

            if (relative.StartsWith(".."))
                return;

            var separators = new[]
            {
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar
            };

            var firstSegment =
                relative
                    .Split(
                        separators,
                        StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault();

            if (string.IsNullOrWhiteSpace(
                    firstSegment) ||
                ShouldIgnoreDirectoryName(
                    firstSegment))
            {
                return;
            }

            var projectDir =
                Path.GetFullPath(
                    Path.Combine(
                        root,
                        firstSegment));

            _observedActivity[
                projectDir] =
                DateTimeOffset.Now;
        }
        catch
        {
        }
    }

    private static IEnumerable<string>
        ResolveRoots(
            IEnumerable<string> configuredRoots)
    {
        foreach (var configured in
                 configuredRoots)
        {
            var resolved =
                NormalizeRoot(configured);

            if (!string.IsNullOrWhiteSpace(
                    resolved))
            {
                yield return resolved;
            }
        }

        foreach (var drive in
                 DriveInfo.GetDrives())
        {
            string? candidate = null;

            try
            {
                if (drive.IsReady)
                {
                    var possible =
                        Path.Combine(
                            drive.RootDirectory.FullName,
                            "CapCut Drafts");

                    if (Directory.Exists(
                            possible))
                    {
                        candidate = possible;
                    }
                }
            }
            catch
            {
            }

            if (!string.IsNullOrWhiteSpace(
                    candidate))
            {
                yield return candidate;
            }
        }

        var localAppData =
            Environment.GetFolderPath(
                Environment.SpecialFolder
                    .LocalApplicationData);

        if (!string.IsNullOrWhiteSpace(
                localAppData))
        {
            yield return Path.Combine(
                localAppData,
                "CapCut",
                "User Data",
                "Projects",
                "com.lveditor.draft");
        }
    }

    private static string? NormalizeRoot(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        try
        {
            var expanded =
                Environment
                    .ExpandEnvironmentVariables(
                        value.Trim().Trim('"'));

            return Path.GetFullPath(
                expanded);
        }
        catch
        {
            return null;
        }
    }

    private static bool ShouldIgnoreDirectoryName(
        string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;

        if (IgnoredDirectoryNames.Contains(
                name))
        {
            return true;
        }

        if (name.StartsWith(
                ".cloud_cache",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (name.StartsWith(
                ".recycle",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        foreach (var watcher in
                 _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents =
                    false;

                watcher.Dispose();
            }
            catch
            {
            }
        }

        _watchers.Clear();
    }
}

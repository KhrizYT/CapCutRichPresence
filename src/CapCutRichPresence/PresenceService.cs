namespace CapCutRichPresence;

internal sealed record PresenceSnapshot(
    string Status,
    bool CapCutDetected,
    bool DiscordConnected,
    string? ProjectName,
    string? ProjectPath,
    string ActivityMode);

internal sealed class PresenceService :
    IAsyncDisposable
{
    private readonly AppConfig _config;

    private DiscordIpcClient _discord =
        new();

    private DraftProjectDetector _draftDetector;



    // This is the editing-session timer. Export no longer resets it.
    private DateTimeOffset? _activityStartedAt;
    private DateTimeOffset? _exportWindowStartedAt;
    private bool _exportWindowWasOpen;

    private string? _lastProjectPath;
    private string? _lastSignature;
    private bool _presenceActive;

    private bool _capCutWasRunning;
    private int _missingCapCutPolls;

    private const int MissingCapCutConfirmPolls =
        4;

    private string? _connectedApplicationId;

    private readonly object _snapshotLock =
        new();

    private PresenceSnapshot _snapshot =
        new(
            "Starting…",
            false,
            false,
            null,
            null,
            "idle");

    public PresenceService(
        AppConfig config)
    {
        _config = config;

        _draftDetector =
            new DraftProjectDetector(
                config.DraftRoots);
    }

    public DraftProjectDetector DraftDetector =>
        _draftDetector;

    public PresenceSnapshot Snapshot
    {
        get
        {
            lock (_snapshotLock)
                return _snapshot;
        }
    }

    public void RefreshDraftRoots()
    {
        var old =
            _draftDetector;

        _draftDetector =
            new DraftProjectDetector(
                _config.DraftRoots);

        old.Dispose();

        var capCut =
            CapCutProcessDetector.Detect();

        if (capCut.IsRunning)
        {
            _draftDetector.BeginSession(
                capCut.ProcessStartedAt);
        }
    }

    public async Task RunAsync(
        CancellationToken cancellationToken)
    {
        while (!cancellationToken
                   .IsCancellationRequested)
        {
            _config.Normalize();

            if (!_config.HasValidApplicationId())
            {
                await ClearPresenceAsync();

                SetSnapshot(
                    "Open Settings and add the Discord Application ID.",
                    false,
                    false,
                    null,
                    null,
                    "configuration");

                await Delay(
                    cancellationToken);

                continue;
            }

            var capCut =
                CapCutProcessDetector.Detect();

            if (!capCut.IsRunning)
            {
                _missingCapCutPolls++;

                if (_capCutWasRunning &&
                    _missingCapCutPolls <
                    MissingCapCutConfirmPolls)
                {
                    SetSnapshot(
                        "CapCut transition detected…",
                        true,
                        _discord.IsConnected,
                        _snapshot.ProjectName,
                        _snapshot.ProjectPath,
                        _snapshot.ActivityMode);

                    await Delay(
                        cancellationToken);

                    continue;
                }

                if (_capCutWasRunning)
                {
                    _draftDetector.EndSession();
                }

                _capCutWasRunning = false;
                _missingCapCutPolls = 0;

                _activityStartedAt = null;
                _exportWindowStartedAt = null;
                _exportWindowWasOpen = false;
                _lastProjectPath = null;
                _lastSignature = null;

                await ClearPresenceAsync();

                SetSnapshot(
                    "Waiting for CapCut…",
                    false,
                    _discord.IsConnected,
                    null,
                    null,
                    "idle");

                await Delay(
                    cancellationToken);

                continue;
            }

            _missingCapCutPolls = 0;

            if (!_capCutWasRunning)
            {
                _capCutWasRunning = true;

                _draftDetector.BeginSession(
                    capCut.ProcessStartedAt);

                _activityStartedAt =
                    DateTimeOffset.Now;

                _lastProjectPath = null;
                _lastSignature = null;

            }

            var project =
                _draftDetector
                    .DetectActiveProject(
                        capCut.ProcessStartedAt,
                        capCut.ProcessId);

            var exportWindow =
                CapCutExportWindowDetector.Detect(
                    capCut.ProcessId);

            var exportProjectName =
                exportWindow.ProjectName
                ?? project?.Name;

            // v1.0.2 intentionally keeps export detection simple:
            // while CapCut's export window is visible, Discord says Exporting.
            // When the export window closes, Discord returns to Editing.
            var isExporting =
                exportWindow.IsExportWindowOpen;

            if (isExporting &&
                !_exportWindowWasOpen)
            {
                _exportWindowStartedAt =
                    DateTimeOffset.Now;

                _exportWindowWasOpen = true;
                _lastSignature = null;
            }
            else if (!isExporting &&
                     _exportWindowWasOpen)
            {
                _exportWindowWasOpen = false;
                _exportWindowStartedAt = null;
                _lastSignature = null;
            }

            if (!await EnsureDiscordAsync(
                    cancellationToken))
            {
                var disconnectedMode =
                    isExporting
                        ? "exporting"
                        : project is null
                            ? "browsing"
                            : "editing";

                SetSnapshot(
                    "CapCut detected, waiting for Discord…",
                    true,
                    false,
                    exportProjectName
                        ?? project?.Name,
                    project?.FolderPath,
                    disconnectedMode);

                await Delay(
                    cancellationToken);

                continue;
            }

            if (!string.Equals(
                    _lastProjectPath,
                    project?.FolderPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                _lastProjectPath =
                    project?.FolderPath;

                // Only a real project switch starts a new editing timer.
                _activityStartedAt =
                    DateTimeOffset.Now;

                _lastSignature = null;
            }

            var mode =
                isExporting
                    ? "exporting"
                    : project is null
                        ? "browsing"
                        : "editing";

            var details =
                isExporting
                    ? _config.ExportDetailsText
                    : project is null
                        ? _config.BrowsingText
                        : _config.DetailsText;

            var visibleProjectName =
                exportProjectName
                ?? project?.Name;

            var state =
                isExporting
                    ? (_config.ShowProjectName
                        ? (visibleProjectName
                           ?? "Project")
                        : _config.HiddenProjectText)
                    : project is not null
                        ? (_config.ShowProjectName
                            ? project.Name
                            : _config.HiddenProjectText)
                        : _config.BrowsingStateText;

            DateTimeOffset? timestampStart;

            if (isExporting)
            {
                timestampStart =
                    _exportWindowStartedAt;
            }
            else if (project is not null)
            {
                // Editing timer is preserved across opening/closing Export.
                timestampStart =
                    _activityStartedAt;
            }
            else
            {
                timestampStart = null;
            }

            var activity =
                new DiscordActivity
                {
                    Type = 0,
                    Details = details,
                    State = state,
                    Timestamps =
                        _config.ShowElapsedTime &&
                        timestampStart is not null
                            ? new DiscordTimestamps
                            {
                                Start =
                                    timestampStart.Value
                                        .ToUnixTimeSeconds()
                            }
                            : null
                };

            var signature =
                $"{details}|{state}|" +
                $"{activity.Timestamps?.Start}";

            if (!_presenceActive ||
                !string.Equals(
                    _lastSignature,
                    signature,
                    StringComparison.Ordinal))
            {
                var success =
                    await _discord
                        .SetActivityAsync(
                            activity,
                            cancellationToken);

                if (!success)
                {
                    _presenceActive = false;
                    _connectedApplicationId =
                        null;
                    _lastSignature = null;

                    SetSnapshot(
                        "Discord disconnected; reconnecting…",
                        true,
                        false,
                        visibleProjectName,
                        project?.FolderPath,
                        mode);

                    await Delay(
                        cancellationToken);

                    continue;
                }

                _presenceActive = true;
                _lastSignature = signature;
            }

            var status =
                isExporting
                    ? $"Exporting: {visibleProjectName ?? "project"}"
                    : project is not null
                        ? $"Editing: {project.Name}"
                        : "CapCut open: browsing projects";

            SetSnapshot(
                status,
                true,
                true,
                visibleProjectName,
                project?.FolderPath,
                mode);

            await Delay(
                cancellationToken);
        }
    }

    public async Task ForceRefreshAsync()
    {
        _lastSignature = null;

        if (_presenceActive &&
            _discord.IsConnected)
        {
            try
            {
                await _discord
                    .SetActivityAsync(
                        null,
                        CancellationToken.None);
            }
            catch
            {
            }

            _presenceActive = false;
        }
    }

    public async Task ClearPresenceAsync()
    {
        if (_discord.IsConnected &&
            _presenceActive)
        {
            try
            {
                await _discord
                    .SetActivityAsync(
                        null,
                        CancellationToken.None);
            }
            catch
            {
            }
        }

        _presenceActive = false;
    }

    public async ValueTask DisposeAsync()
    {
        await ClearPresenceAsync();

        await _discord.DisposeAsync();

        _draftDetector.Dispose();
    }

    private async Task<bool> EnsureDiscordAsync(
        CancellationToken cancellationToken)
    {
        var appId =
            _config.DiscordApplicationId
                .Trim();

        if (_discord.IsConnected &&
            string.Equals(
                _connectedApplicationId,
                appId,
                StringComparison.Ordinal))
        {
            return true;
        }

        if (_discord.IsConnected ||
            _connectedApplicationId is not null)
        {
            await _discord.DisposeAsync();

            _discord =
                new DiscordIpcClient();
        }

        var connected =
            await _discord.ConnectAsync(
                appId,
                cancellationToken);

        if (connected)
        {
            _connectedApplicationId =
                appId;

            _lastSignature = null;
        }
        else
        {
            _connectedApplicationId =
                null;
        }

        return connected;
    }

    private Task Delay(
        CancellationToken cancellationToken)
    {
        return Task.Delay(
            _config.PollIntervalMs,
            cancellationToken);
    }

    private void SetSnapshot(
        string status,
        bool capCutDetected,
        bool discordConnected,
        string? projectName,
        string? projectPath,
        string activityMode)
    {
        lock (_snapshotLock)
        {
            _snapshot =
                new PresenceSnapshot(
                    status,
                    capCutDetected,
                    discordConnected,
                    projectName,
                    projectPath,
                    activityMode);
        }
    }
}

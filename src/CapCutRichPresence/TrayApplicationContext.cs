using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CapCutRichPresence;

internal sealed class TrayApplicationContext :
    ApplicationContext
{
    private readonly CancellationTokenSource _cts =
        new();

    private readonly AppConfig _config;
    private readonly PresenceService _presenceService;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _openProjectFolderItem;
    private readonly System.Windows.Forms.Timer _uiTimer;
    private readonly Task _workerTask;

    private SettingsForm? _settingsForm;
    private readonly ExportProbeRecorder _exportProbe = new();

    public TrayApplicationContext()
    {
        _config = AppConfig.Load();
        _config.Normalize();

        _presenceService =
            new PresenceService(_config);

        _statusItem =
            new ToolStripMenuItem("Starting…")
            {
                Enabled = false
            };

        var settingsItem =
            new ToolStripMenuItem(
                "Settings…");

        settingsItem.Click += (_, _) =>
            ShowSettings();

        _openProjectFolderItem =
            new ToolStripMenuItem(
                "Open active project folder")
            {
                Enabled = false
            };

        _openProjectFolderItem.Click += (_, _) =>
            OpenActiveProjectFolder();

        var openDataFolderItem =
            new ToolStripMenuItem(
                "Open app data folder");

        openDataFolderItem.Click += (_, _) =>
            OpenAppDataFolder();

        var aboutItem =
            new ToolStripMenuItem(
                $"About… ({AppInfo.DisplayVersion})");

        aboutItem.Click += (_, _) =>
        {
            using var about = new AboutForm();
            about.ShowDialog();
        };

        var showProjectNameItem =
            new ToolStripMenuItem(
                "Show project name")
            {
                CheckOnClick = true,
                Checked =
                    _config.ShowProjectName
            };

        showProjectNameItem.CheckedChanged +=
            async (_, _) =>
            {
                _config.ShowProjectName =
                    showProjectNameItem.Checked;

                _config.Save();

                await _presenceService
                    .ForceRefreshAsync();
            };

        var showTimeItem =
            new ToolStripMenuItem(
                "Show elapsed time")
            {
                CheckOnClick = true,
                Checked =
                    _config.ShowElapsedTime
            };

        showTimeItem.CheckedChanged +=
            async (_, _) =>
            {
                _config.ShowElapsedTime =
                    showTimeItem.Checked;

                _config.Save();

                await _presenceService
                    .ForceRefreshAsync();
            };

        var startWithWindowsItem =
            new ToolStripMenuItem(
                "Start with Windows")
            {
                CheckOnClick = true,
                Checked =
                    StartupManager.IsEnabled()
            };

        startWithWindowsItem.CheckedChanged +=
            (_, _) =>
            {
                var requested =
                    startWithWindowsItem.Checked;

                if (!StartupManager.SetEnabled(
                        requested))
                {
                    startWithWindowsItem.CheckedChanged -=
                        (_, _) => { };

                    startWithWindowsItem.Checked =
                        !requested;

                    MessageBox.Show(
                        "Windows startup could not be changed.",
                        "CapCut Rich Presence",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);

                    return;
                }

                _config.StartWithWindows =
                    requested;

                _config.Save();
            };

        var diagnosticsMenu =
            new ToolStripMenuItem(
                "Diagnostics");

        var exportProbeMenu =
            new ToolStripMenuItem(
                "Export probe");

        var startExportProbeItem =
            new ToolStripMenuItem(
                "Start recording");

        var stopExportProbeItem =
            new ToolStripMenuItem(
                "Stop recording && open log")
            {
                Enabled = false
            };

        startExportProbeItem.Click +=
            (_, _) =>
            {
                var path =
                    _exportProbe.Start(
                        _presenceService
                            .DraftDetector
                            .Roots);

                startExportProbeItem.Enabled =
                    false;

                stopExportProbeItem.Enabled =
                    true;

                _notifyIcon.ShowBalloonTip(
                    4000,
                    "Export probe recording",
                    "Now start an export in CapCut. Let it run for at least 10 seconds, then stop the recording.",
                    ToolTipIcon.Info);
            };

        stopExportProbeItem.Click +=
            async (_, _) =>
            {
                var path =
                    await _exportProbe.StopAsync();

                startExportProbeItem.Enabled =
                    true;

                stopExportProbeItem.Enabled =
                    false;

                if (!string.IsNullOrWhiteSpace(path) &&
                    File.Exists(path))
                {
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName =
                                "notepad.exe",
                            Arguments =
                                $"\"{path}\"",
                            UseShellExecute = true
                        });
                }
            };

        exportProbeMenu.DropDownItems.Add(
            startExportProbeItem);

        exportProbeMenu.DropDownItems.Add(
            stopExportProbeItem);

        diagnosticsMenu.DropDownItems.Add(
            exportProbeMenu);

        var saveDiagnosticItem =
            new ToolStripMenuItem(
                "Save draft diagnostic");

        saveDiagnosticItem.Click += (_, _) =>
            SaveDraftDiagnostic();

        diagnosticsMenu
            .DropDownItems
            .Add(saveDiagnosticItem);

        var exitItem =
            new ToolStripMenuItem("Exit");

        exitItem.Click += async (_, _) =>
        {
            exitItem.Enabled = false;
            await ExitAsync();
        };

        var menu = new ContextMenuStrip();

        menu.Items.Add(_statusItem);
        menu.Items.Add(
            new ToolStripSeparator());

        menu.Items.Add(settingsItem);
        menu.Items.Add(
            _openProjectFolderItem);
        menu.Items.Add(openDataFolderItem);

        menu.Items.Add(
            new ToolStripSeparator());

        menu.Items.Add(showProjectNameItem);
        menu.Items.Add(showTimeItem);
        menu.Items.Add(startWithWindowsItem);

        menu.Items.Add(
            new ToolStripSeparator());

        menu.Items.Add(diagnosticsMenu);
        menu.Items.Add(aboutItem);
        menu.Items.Add(exitItem);

        _notifyIcon =
            new NotifyIcon
            {
                Icon = LoadApplicationIcon(),
                Text = "CapCut Rich Presence",
                Visible = true,
                ContextMenuStrip = menu
            };

        _notifyIcon.DoubleClick += (_, _) =>
            ShowSettings();

        _uiTimer =
            new System.Windows.Forms.Timer
            {
                Interval = 1000,
                Enabled = true
            };

        _uiTimer.Tick += (_, _) =>
        {
            var snapshot =
                _presenceService.Snapshot;

            _statusItem.Text =
                snapshot.Status;

            _openProjectFolderItem.Enabled =
                !string.IsNullOrWhiteSpace(
                    snapshot.ProjectPath)
                && Directory.Exists(
                    snapshot.ProjectPath);

            var tooltip =
                snapshot.ProjectName is not null
                    ? $"CapCut • {snapshot.ProjectName}"
                    : snapshot.CapCutDetected
                        ? "CapCut • Browsing projects"
                        : "CapCut Rich Presence";

            _notifyIcon.Text =
                tooltip.Length <= 63
                    ? tooltip
                    : tooltip[..63];
        };

        _workerTask =
            Task.Run(
                async () =>
                {
                    try
                    {
                        await _presenceService
                            .RunAsync(
                                _cts.Token);
                    }
                    catch (
                        OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error(
                            "Presence worker failed.",
                            ex);

                        MessageBox.Show(
                            $"The presence service stopped unexpectedly. A log was saved to:\n{AppLogger.CurrentLogPath}",
                            AppInfo.ProductName,
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                });

        if (!_config.HasValidApplicationId())
        {
            EventHandler? firstIdle = null;

            firstIdle = (_, _) =>
            {
                Application.Idle -= firstIdle;
                ShowSettings();
            };

            Application.Idle += firstIdle;
        }
    }

    private void ShowSettings()
    {
        if (_settingsForm is not null &&
            !_settingsForm.IsDisposed)
        {
            _settingsForm.Activate();
            return;
        }

        _settingsForm =
            new SettingsForm(
                _config,
                async () =>
                {
                    _presenceService
                        .RefreshDraftRoots();

                    await _presenceService
                        .ForceRefreshAsync();
                });

        _settingsForm.FormClosed +=
            (_, _) =>
            {
                _settingsForm = null;
            };

        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void OpenActiveProjectFolder()
    {
        var snapshot =
            _presenceService.Snapshot;

        if (string.IsNullOrWhiteSpace(
                snapshot.ProjectPath)
            || !Directory.Exists(
                snapshot.ProjectPath))
        {
            return;
        }

        try
        {
            Process.Start(
                new ProcessStartInfo
                {
                    FileName =
                        snapshot.ProjectPath,
                    UseShellExecute = true
                });
        }
        catch
        {
        }
    }

    private void OpenAppDataFolder()
    {
        try
        {
            Directory.CreateDirectory(
                AppConfig.ConfigDirectory);

            Process.Start(
                new ProcessStartInfo
                {
                    FileName = AppConfig.ConfigDirectory,
                    UseShellExecute = true
                });
        }
        catch
        {
        }
    }

    private void SaveDraftDiagnostic()
    {
        try
        {
            var capCut =
                CapCutProcessDetector.Detect();

            var diagnostic =
                _presenceService
                    .DraftDetector
                    .BuildDiagnosticText(
                        capCut.ProcessStartedAt,
                        capCut.ProcessId);

            var path =
                Path.Combine(
                    AppConfig.ConfigDirectory,
                    "capcut-draft-diagnostic.txt");

            File.WriteAllText(
                path,
                diagnostic);

            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.ToString(),
                "Diagnostic error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private async Task ExitAsync()
    {
        _cts.Cancel();

        try
        {
            await _presenceService
                .ClearPresenceAsync();
        }
        catch
        {
        }

        _notifyIcon.Visible = false;
        _uiTimer.Stop();

        try
        {
            await _workerTask;
        }
        catch
        {
        }

        try
        {
            await _exportProbe.StopAsync();
        }
        catch
        {
        }

        _exportProbe.Dispose();

        await _presenceService
            .DisposeAsync();

        _settingsForm?.Close();
        _uiTimer.Dispose();
        _notifyIcon.Dispose();
        _cts.Dispose();

        ExitThread();
    }

    private static Icon LoadApplicationIcon()
    {
        try
        {
            var executable =
                Environment.ProcessPath;

            if (!string.IsNullOrWhiteSpace(
                    executable))
            {
                return Icon
                    .ExtractAssociatedIcon(
                        executable)
                    ?? SystemIcons.Application;
            }
        }
        catch
        {
        }

        return SystemIcons.Application;
    }

}

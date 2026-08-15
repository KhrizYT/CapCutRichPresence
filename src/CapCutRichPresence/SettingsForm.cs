using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace CapCutRichPresence;

internal sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly Func<Task> _onSaved;

    private readonly TextBox _applicationId;
    private readonly TextBox _draftRoot;
    private readonly CheckBox _showProjectName;
    private readonly CheckBox _showElapsedTime;
    private readonly CheckBox _startWithWindows;
    private readonly TextBox _detailsText;

    public SettingsForm(
        AppConfig config,
        Func<Task> onSaved)
    {
        _config = config;
        _onSaved = onSaved;

        Text =
            $"{AppInfo.ProductName} — Settings";

        Width = 580;
        Height = 530;
        MinimumSize = new Size(580, 530);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Icon = LoadIcon();

        var title = new Label
        {
            Text = AppInfo.ProductName,
            Font = new Font(
                Font.FontFamily,
                16,
                FontStyle.Bold),
            AutoSize = true,
            Left = 24,
            Top = 20
        };

        var version = new Label
        {
            Text = AppInfo.DisplayVersion,
            AutoSize = true,
            Left = 25,
            Top = 54
        };

        var subtitle = new Label
        {
            Text = "Automatic Discord activity for CapCut Desktop.",
            AutoSize = true,
            Left = 25,
            Top = 78
        };

        var appIdLabel = new Label
        {
            Text = "Discord Application ID",
            AutoSize = true,
            Left = 25,
            Top = 116
        };

        _applicationId = new TextBox
        {
            Left = 25,
            Top = 139,
            Width = 515,
            Text = _config.DiscordApplicationId
        };

        var appIdHelp = new Label
        {
            Text = "Public builds can bundle one shared Application ID; advanced users may replace it here.",
            AutoSize = true,
            Left = 25,
            Top = 167
        };

        var rootLabel = new Label
        {
            Text = "Custom drafts folder (optional — automatic detection is enabled)",
            AutoSize = true,
            Left = 25,
            Top = 199
        };

        _draftRoot = new TextBox
        {
            Left = 25,
            Top = 222,
            Width = 415,
            Text = _config.DraftRoots.FirstOrDefault() ?? ""
        };

        var browseButton = new Button
        {
            Text = "Browse…",
            Left = 450,
            Top = 220,
            Width = 90,
            Height = 27
        };

        browseButton.Click += (_, _) => BrowseDraftRoot();

        var detailsLabel = new Label
        {
            Text = "Discord editing text",
            AutoSize = true,
            Left = 25,
            Top = 263
        };

        _detailsText = new TextBox
        {
            Left = 25,
            Top = 286,
            Width = 515,
            Text = _config.DetailsText
        };

        _showProjectName = new CheckBox
        {
            Text = "Show project name on Discord",
            Left = 25,
            Top = 330,
            Width = 280,
            Checked = _config.ShowProjectName
        };

        _showElapsedTime = new CheckBox
        {
            Text = "Show elapsed editing/export time",
            Left = 25,
            Top = 360,
            Width = 300,
            Checked = _config.ShowElapsedTime
        };

        _startWithWindows = new CheckBox
        {
            Text = "Start automatically with Windows",
            Left = 25,
            Top = 390,
            Width = 300,
            Checked =
                StartupManager.IsEnabled() ||
                _config.StartWithWindows
        };

        var dataButton = new Button
        {
            Text = "Open data folder",
            Left = 25,
            Top = 430,
            Width = 120,
            Height = 30
        };

        dataButton.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(
                    AppConfig.ConfigDirectory);

                Process.Start(
                    new ProcessStartInfo
                    {
                        FileName =
                            AppConfig.ConfigDirectory,
                        UseShellExecute = true
                    });
            }
            catch
            {
            }
        };

        var cancelButton = new Button
        {
            Text = "Cancel",
            Left = 355,
            Top = 430,
            Width = 88,
            Height = 30,
            DialogResult = DialogResult.Cancel
        };

        var saveButton = new Button
        {
            Text = "Save",
            Left = 452,
            Top = 430,
            Width = 88,
            Height = 30
        };

        saveButton.Click += async (_, _) =>
        {
            await SaveAsync();
        };

        var disclaimer = new Label
        {
            Text = AppInfo.Disclaimer,
            AutoSize = false,
            Left = 25,
            Top = 470,
            Width = 515,
            Height = 35
        };

        Controls.AddRange(
            new Control[]
            {
                title,
                version,
                subtitle,
                appIdLabel,
                _applicationId,
                appIdHelp,
                rootLabel,
                _draftRoot,
                browseButton,
                detailsLabel,
                _detailsText,
                _showProjectName,
                _showElapsedTime,
                _startWithWindows,
                dataButton,
                cancelButton,
                saveButton,
                disclaimer
            });

        AcceptButton = saveButton;
        CancelButton = cancelButton;
    }

    private void BrowseDraftRoot()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description =
                "Choose the folder that contains your CapCut project folders.",
            UseDescriptionForTitle = true
        };

        if (Directory.Exists(_draftRoot.Text))
        {
            dialog.SelectedPath = _draftRoot.Text;
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _draftRoot.Text = dialog.SelectedPath;
        }
    }

    private async Task SaveAsync()
    {
        var appId = _applicationId.Text.Trim();

        if (string.IsNullOrWhiteSpace(appId) ||
            !appId.All(char.IsDigit))
        {
            MessageBox.Show(
                this,
                "Paste a valid numeric Discord Application ID.",
                AppInfo.ProductName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);

            _applicationId.Focus();
            return;
        }

        _config.DiscordApplicationId = appId;
        _config.ShowProjectName = _showProjectName.Checked;
        _config.ShowElapsedTime = _showElapsedTime.Checked;

        _config.DetailsText =
            string.IsNullOrWhiteSpace(_detailsText.Text)
                ? "Editing in CapCut"
                : _detailsText.Text.Trim();

        _config.StartWithWindows = _startWithWindows.Checked;
        _config.DraftRoots.Clear();

        if (!string.IsNullOrWhiteSpace(_draftRoot.Text))
        {
            _config.DraftRoots.Add(_draftRoot.Text.Trim());
        }

        _config.Normalize();
        _config.Save();

        var startupOk =
            StartupManager.SetEnabled(
                _config.StartWithWindows);

        if (!startupOk &&
            _config.StartWithWindows)
        {
            MessageBox.Show(
                this,
                "Settings were saved, but Windows startup could not be enabled.",
                AppInfo.ProductName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        await _onSaved();

        DialogResult = DialogResult.OK;
        Close();
    }

    private static Icon? LoadIcon()
    {
        try
        {
            var executable = Environment.ProcessPath;

            return string.IsNullOrWhiteSpace(executable)
                ? null
                : Icon.ExtractAssociatedIcon(executable);
        }
        catch
        {
            return null;
        }
    }
}

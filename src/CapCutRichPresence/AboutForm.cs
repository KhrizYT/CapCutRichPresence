using System.Drawing;
using System.Windows.Forms;

namespace CapCutRichPresence;

internal sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = $"About {AppInfo.ProductName}";
        Width = 480;
        Height = 285;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var title = new Label
        {
            Text = AppInfo.ProductName,
            Font = new Font(
                Font.FontFamily,
                16,
                FontStyle.Bold),
            AutoSize = true,
            Left = 24,
            Top = 24
        };

        var version = new Label
        {
            Text = AppInfo.DisplayVersion,
            AutoSize = true,
            Left = 25,
            Top = 62
        };

        var description = new Label
        {
            Text =
                "Automatic Discord Rich Presence for CapCut Desktop.\n\n" +
                "States include Home, Editing, Preparing export, and Exporting.",
            AutoSize = false,
            Left = 25,
            Top = 92,
            Width = 420,
            Height = 70
        };

        var disclaimer = new Label
        {
            Text = AppInfo.Disclaimer,
            AutoSize = false,
            Left = 25,
            Top = 165,
            Width = 420,
            Height = 45
        };

        var closeButton = new Button
        {
            Text = "OK",
            Left = 355,
            Top = 215,
            Width = 90,
            DialogResult = DialogResult.OK
        };

        Controls.AddRange(
            new Control[]
            {
                title,
                version,
                description,
                disclaimer,
                closeButton
            });

        AcceptButton = closeButton;
        CancelButton = closeButton;
    }
}

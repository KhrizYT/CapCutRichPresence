using System.Threading;
using System.Windows.Forms;

namespace CapCutRichPresence;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(
            true,
            @"Local\CapCutRichPresence",
            out var isFirstInstance);

        if (!isFirstInstance)
        {
            MessageBox.Show(
                "CapCut Rich Presence is already running in the system tray.",
                AppInfo.ProductName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(
            UnhandledExceptionMode.CatchException);

        Application.ThreadException += (_, e) =>
        {
            AppLogger.Error(
                "Unhandled UI exception.",
                e.Exception);

            MessageBox.Show(
                $"An unexpected error occurred. A diagnostic log was saved to:\n{AppLogger.CurrentLogPath}",
                AppInfo.ProductName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        };

        AppDomain.CurrentDomain.UnhandledException +=
            (_, e) =>
            {
                AppLogger.Error(
                    "Unhandled application exception.",
                    e.ExceptionObject as Exception);
            };

        TaskScheduler.UnobservedTaskException +=
            (_, e) =>
            {
                AppLogger.Error(
                    "Unobserved task exception.",
                    e.Exception);
                e.SetObserved();
            };

        AppLogger.Info(
            $"Starting {AppInfo.ProductName} {AppInfo.DisplayVersion}.");

        Application.Run(
            new TrayApplicationContext());
    }
}

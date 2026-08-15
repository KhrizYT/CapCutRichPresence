using System.Runtime.InteropServices;
using System.Text;

namespace CapCutRichPresence;

internal sealed record CapCutExportState(
    bool IsExportWindowOpen,
    string? ProjectName,
    string? WindowTitle)
{
    public static readonly CapCutExportState NotExporting =
        new(false, null, null);
}

internal static class CapCutExportWindowDetector
{
    public static CapCutExportState Detect(
        int? capCutProcessId)
    {
        if (capCutProcessId is null)
            return CapCutExportState.NotExporting;

        CapCutExportState? found = null;

        NativeMethods.EnumWindows(
            (hWnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hWnd))
                    return true;

                NativeMethods.GetWindowThreadProcessId(
                    hWnd,
                    out var pid);

                if (pid != (uint)capCutProcessId.Value)
                    return true;

                var title =
                    GetWindowTitle(hWnd);

                if (!LooksLikeExportWindow(title))
                    return true;

                found =
                    new CapCutExportState(
                        true,
                        ExtractProjectName(title),
                        title);

                return false;
            },
            IntPtr.Zero);

        return found
            ?? CapCutExportState.NotExporting;
    }

    private static bool LooksLikeExportWindow(
        string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        var value =
            title.Trim().ToLowerInvariant();

        // Confirmed on the tested Spanish CapCut build:
        // "Exportar-ProjectName"
        //
        // Also accept other common/localized forms for a future public build.
        return value.StartsWith("exportar-") ||
               value.StartsWith("exportar -") ||
               value.StartsWith("export-") ||
               value.StartsWith("export -") ||
               value.StartsWith("exporting-") ||
               value.StartsWith("exporting -") ||
               value.StartsWith("exporter-") ||
               value.StartsWith("exporter -") ||
               value.StartsWith("exportieren-") ||
               value.StartsWith("exportieren -") ||
               value.StartsWith("esporta-") ||
               value.StartsWith("esporta -") ||
               value.StartsWith("esportazione-") ||
               value.StartsWith("esportazione -");
    }

    private static string? ExtractProjectName(
        string title)
    {
        var separator =
            title.IndexOf('-');

        if (separator < 0 ||
            separator >= title.Length - 1)
        {
            return null;
        }

        var name =
            title[(separator + 1)..]
                .Trim();

        return string.IsNullOrWhiteSpace(name)
            ? null
            : name.Length <= 128
                ? name
                : name[..128];
    }

    private static string GetWindowTitle(
        IntPtr hWnd)
    {
        var length =
            NativeMethods.GetWindowTextLength(
                hWnd);

        var builder =
            new StringBuilder(
                Math.Max(length + 1, 256));

        NativeMethods.GetWindowText(
            hWnd,
            builder,
            builder.Capacity);

        return builder
            .ToString()
            .Trim();
    }

    private static class NativeMethods
    {
        internal delegate bool EnumWindowsProc(
            IntPtr hWnd,
            IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(
            EnumWindowsProc callback,
            IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(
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
    }
}

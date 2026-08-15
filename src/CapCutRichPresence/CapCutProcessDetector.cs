using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CapCutRichPresence;

internal sealed record CapCutProcessState(
    bool IsRunning,
    int? ProcessId,
    DateTimeOffset? ProcessStartedAt)
{
    public static readonly CapCutProcessState NotRunning =
        new(false, null, null);
}

internal static class CapCutProcessDetector
{
    public static CapCutProcessState Detect()
    {
        var capCutProcesses =
            GetCapCutProcesses();

        if (capCutProcesses.Count == 0)
            return CapCutProcessState.NotRunning;

        try
        {
            var processById =
                capCutProcesses
                    .GroupBy(p => p.Id)
                    .ToDictionary(
                        g => g.Key,
                        g => g.First());

            var visibleWindows =
                EnumerateVisibleTopLevelWindows();

            var matchingWindows =
                visibleWindows
                    .Where(w =>
                        processById.ContainsKey(
                            w.ProcessId))
                    .OrderByDescending(
                        w => ScoreWindow(w))
                    .ToList();

            if (matchingWindows.Count == 0)
            {
                // CapCut helper/background processes may still be alive,
                // but without a visible top-level CapCut window we treat
                // the desktop app as closed.
                return CapCutProcessState.NotRunning;
            }

            var selectedWindow =
                matchingWindows[0];

            var selectedProcess =
                processById[
                    selectedWindow.ProcessId];

            return new CapCutProcessState(
                true,
                selectedProcess.Id,
                SafeStartTime(
                    selectedProcess));
        }
        finally
        {
            foreach (var process in
                     capCutProcesses)
            {
                process.Dispose();
            }
        }
    }

    private static List<Process>
        GetCapCutProcesses()
    {
        var result =
            new List<Process>();

        foreach (var process in
                 Process.GetProcesses())
        {
            try
            {
                if (process.ProcessName.Contains(
                        "capcut",
                        StringComparison.OrdinalIgnoreCase))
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

    private static List<WindowInfo>
        EnumerateVisibleTopLevelWindows()
    {
        var result =
            new List<WindowInfo>();

        NativeMethods.EnumWindows(
            (hWnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(
                        hWnd))
                {
                    return true;
                }

                NativeMethods
                    .GetWindowThreadProcessId(
                        hWnd,
                        out var processId);

                if (processId == 0)
                    return true;

                var title =
                    GetWindowTitle(hWnd);

                var className =
                    GetWindowClassName(hWnd);

                result.Add(
                    new WindowInfo(
                        hWnd,
                        (int)processId,
                        title,
                        className));

                return true;
            },
            IntPtr.Zero);

        return result;
    }

    private static int ScoreWindow(
        WindowInfo window)
    {
        var score = 0;

        if (!string.IsNullOrWhiteSpace(
                window.Title))
        {
            score += 50;
        }

        if (window.Title.Equals(
                "CapCut",
                StringComparison.OrdinalIgnoreCase))
        {
            score += 200;
        }

        if (window.Title.Contains(
                "CapCut",
                StringComparison.OrdinalIgnoreCase))
        {
            score += 100;
        }

        // Qt/QML based CapCut windows often expose Qt-ish class names.
        if (window.ClassName.Contains(
                "Qt",
                StringComparison.OrdinalIgnoreCase) ||
            window.ClassName.Contains(
                "QML",
                StringComparison.OrdinalIgnoreCase))
        {
            score += 20;
        }

        return score;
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

    private static string GetWindowClassName(
        IntPtr hWnd)
    {
        var builder =
            new StringBuilder(256);

        NativeMethods.GetClassName(
            hWnd,
            builder,
            builder.Capacity);

        return builder
            .ToString()
            .Trim();
    }

    private static DateTimeOffset
        SafeStartTime(
            Process process)
    {
        try
        {
            return new DateTimeOffset(
                process.StartTime);
        }
        catch
        {
            return DateTimeOffset.Now;
        }
    }

    private sealed record WindowInfo(
        IntPtr Handle,
        int ProcessId,
        string Title,
        string ClassName);

    private static class NativeMethods
    {
        internal delegate bool EnumWindowsProc(
            IntPtr hWnd,
            IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(
            UnmanagedType.Bool)]
        internal static extern bool EnumWindows(
            EnumWindowsProc lpEnumFunc,
            IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(
            UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(
            IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern uint
            GetWindowThreadProcessId(
                IntPtr hWnd,
                out uint lpdwProcessId);

        [DllImport(
            "user32.dll",
            CharSet = CharSet.Unicode)]
        internal static extern int
            GetWindowText(
                IntPtr hWnd,
                StringBuilder lpString,
                int nMaxCount);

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
                StringBuilder lpClassName,
                int nMaxCount);
    }
}

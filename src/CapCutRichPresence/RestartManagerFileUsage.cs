using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CapCutRichPresence;

internal sealed record FileUsageProbeResult(
    bool Success,
    IReadOnlyList<string> FilesChecked,
    IReadOnlyList<int> ProcessIds,
    IReadOnlyList<string> ProcessNames,
    string? Error)
{
    public bool IsUsedByProcess(int? processId)
    {
        return processId is not null &&
               ProcessIds.Contains(processId.Value);
    }
}

internal static class RestartManagerFileUsage
{
    private const int ErrorSuccess = 0;
    private const int ErrorMoreData = 234;
    private const int SessionKeyLength = 32;

    public static FileUsageProbeResult Probe(
        IEnumerable<string> paths)
    {
        var files = paths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(32)
            .ToArray();

        if (files.Length == 0)
        {
            return new FileUsageProbeResult(
                true,
                files,
                Array.Empty<int>(),
                Array.Empty<string>(),
                null);
        }

        uint sessionHandle = 0;
        var sessionKey =
            new StringBuilder(SessionKeyLength + 1);

        var startResult =
            NativeMethods.RmStartSession(
                out sessionHandle,
                0,
                sessionKey);

        if (startResult != ErrorSuccess)
        {
            return new FileUsageProbeResult(
                false,
                files,
                Array.Empty<int>(),
                Array.Empty<string>(),
                $"RmStartSession failed: {startResult}");
        }

        try
        {
            var registerResult =
                NativeMethods.RmRegisterResources(
                    sessionHandle,
                    (uint)files.Length,
                    files,
                    0,
                    null,
                    0,
                    null);

            if (registerResult != ErrorSuccess)
            {
                return new FileUsageProbeResult(
                    false,
                    files,
                    Array.Empty<int>(),
                    Array.Empty<string>(),
                    $"RmRegisterResources failed: {registerResult}");
            }

            uint needed = 0;
            uint count = 0;
            uint rebootReasons = 0;

            var firstResult =
                NativeMethods.RmGetList(
                    sessionHandle,
                    out needed,
                    ref count,
                    null,
                    ref rebootReasons);

            if (firstResult == ErrorSuccess &&
                needed == 0)
            {
                return new FileUsageProbeResult(
                    true,
                    files,
                    Array.Empty<int>(),
                    Array.Empty<string>(),
                    null);
            }

            if (firstResult != ErrorMoreData &&
                firstResult != ErrorSuccess)
            {
                return new FileUsageProbeResult(
                    false,
                    files,
                    Array.Empty<int>(),
                    Array.Empty<string>(),
                    $"RmGetList(size) failed: {firstResult}");
            }

            if (needed == 0)
            {
                return new FileUsageProbeResult(
                    true,
                    files,
                    Array.Empty<int>(),
                    Array.Empty<string>(),
                    null);
            }

            var processes =
                new NativeMethods.RM_PROCESS_INFO[needed];

            count = needed;

            var secondResult =
                NativeMethods.RmGetList(
                    sessionHandle,
                    out needed,
                    ref count,
                    processes,
                    ref rebootReasons);

            if (secondResult != ErrorSuccess)
            {
                return new FileUsageProbeResult(
                    false,
                    files,
                    Array.Empty<int>(),
                    Array.Empty<string>(),
                    $"RmGetList(data) failed: {secondResult}");
            }

            var ids = new List<int>();
            var names = new List<string>();

            for (var i = 0; i < count; i++)
            {
                var pid =
                    processes[i]
                        .Process
                        .dwProcessId;

                if (pid <= 0)
                    continue;

                ids.Add(pid);

                var name =
                    processes[i].strAppName;

                if (string.IsNullOrWhiteSpace(name))
                {
                    try
                    {
                        using var process =
                            Process.GetProcessById(pid);

                        name = process.ProcessName;
                    }
                    catch
                    {
                        name = $"PID {pid}";
                    }
                }

                names.Add(name);
            }

            return new FileUsageProbeResult(
                true,
                files,
                ids
                    .Distinct()
                    .ToArray(),
                names
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                null);
        }
        finally
        {
            NativeMethods.RmEndSession(
                sessionHandle);
        }
    }

    private static class NativeMethods
    {
        private const int CchRmMaxAppName = 255;
        private const int CchRmMaxSvcName = 63;

        [StructLayout(LayoutKind.Sequential)]
        internal struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME
                ProcessStartTime;
        }

        internal enum RM_APP_TYPE
        {
            RmUnknownApp = 0,
            RmMainWindow = 1,
            RmOtherWindow = 2,
            RmService = 3,
            RmExplorer = 4,
            RmConsole = 5,
            RmCritical = 1000
        }

        [StructLayout(
            LayoutKind.Sequential,
            CharSet = CharSet.Unicode)]
        internal struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;

            [MarshalAs(
                UnmanagedType.ByValTStr,
                SizeConst = CchRmMaxAppName + 1)]
            public string strAppName;

            [MarshalAs(
                UnmanagedType.ByValTStr,
                SizeConst = CchRmMaxSvcName + 1)]
            public string strServiceShortName;

            public RM_APP_TYPE ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;

            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }

        [DllImport(
            "Rstrtmgr.dll",
            CharSet = CharSet.Unicode)]
        internal static extern int RmStartSession(
            out uint pSessionHandle,
            int dwSessionFlags,
            StringBuilder strSessionKey);

        [DllImport(
            "Rstrtmgr.dll",
            CharSet = CharSet.Unicode)]
        internal static extern int RmRegisterResources(
            uint dwSessionHandle,
            uint nFiles,
            string[] rgsFilenames,
            uint nApplications,
            RM_UNIQUE_PROCESS[]? rgApplications,
            uint nServices,
            string[]? rgsServiceNames);

        [DllImport(
            "Rstrtmgr.dll",
            CharSet = CharSet.Unicode)]
        internal static extern int RmGetList(
            uint dwSessionHandle,
            out uint pnProcInfoNeeded,
            ref uint pnProcInfo,
            [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
            ref uint lpdwRebootReasons);

        [DllImport("Rstrtmgr.dll")]
        internal static extern int RmEndSession(
            uint pSessionHandle);
    }
}

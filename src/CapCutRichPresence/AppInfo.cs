using System.Reflection;

namespace CapCutRichPresence;

internal static class AppInfo
{
    public const string ProductName = "CapCut Rich Presence";

    public static string Version
    {
        get
        {
            return Assembly
                .GetExecutingAssembly()
                .GetName()
                .Version?
                .ToString(3)
                ?? "1.0.0";
        }
    }

    public static string DisplayVersion =>
        $"v{Version}";

    public const string Disclaimer =
        "Unofficial community integration. Not affiliated with or endorsed by CapCut, ByteDance, or Discord.";
}

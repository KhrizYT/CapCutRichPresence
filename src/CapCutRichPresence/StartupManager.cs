using Microsoft.Win32;

namespace CapCutRichPresence;

internal static class StartupManager
{
    private const string RunKey =
        @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const string ValueName =
        "CapCutRichPresence";

    public static bool IsEnabled()
    {
        try
        {
            using var key =
                Registry.CurrentUser.OpenSubKey(
                    RunKey,
                    writable: false);

            return key?.GetValue(ValueName) is string value
                && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key =
                Registry.CurrentUser.CreateSubKey(
                    RunKey,
                    writable: true);

            if (key is null)
                return false;

            if (!enabled)
            {
                key.DeleteValue(
                    ValueName,
                    throwOnMissingValue: false);

                return true;
            }

            var executable =
                Environment.ProcessPath;

            if (string.IsNullOrWhiteSpace(executable))
                return false;

            key.SetValue(
                ValueName,
                $"\"{executable}\"",
                RegistryValueKind.String);

            return true;
        }
        catch
        {
            return false;
        }
    }
}

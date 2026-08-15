using System.IO;
using System.Text.Json;

namespace CapCutRichPresence;

internal sealed class AppConfig
{
    public string DiscordApplicationId { get; set; } =
        "PUT_YOUR_DISCORD_APPLICATION_ID_HERE";

    public int PollIntervalMs { get; set; } = 500;
    public bool ShowProjectName { get; set; } = true;
    public bool ShowElapsedTime { get; set; } = true;
    public string DetailsText { get; set; } = "Editing in CapCut";
    public string ExportDetailsText { get; set; } = "Exporting in CapCut";
    public string PreparingExportText { get; set; } = "Preparing export";
    public string HiddenProjectText { get; set; } = "Editing a project";
    public string BrowsingText { get; set; } = "Browsing projects";
    public string BrowsingStateText { get; set; } = "No project open";
    public bool StartWithWindows { get; set; } = false;
    public List<string> DraftRoots { get; set; } = new();
    public List<string> ExportRoots { get; set; } = new();

    public static string ConfigDirectory =>
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "CapCutRichPresence");

    public static string ConfigPath =>
        Path.Combine(ConfigDirectory, "config.json");

    private static string BundledConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    public static AppConfig Load()
    {
        Directory.CreateDirectory(ConfigDirectory);

        if (!File.Exists(ConfigPath))
        {
            try
            {
                if (File.Exists(BundledConfigPath))
                {
                    File.Copy(
                        BundledConfigPath,
                        ConfigPath,
                        overwrite: false);
                }
            }
            catch
            {
            }
        }

        try
        {
            if (!File.Exists(ConfigPath))
            {
                var defaults = new AppConfig();
                defaults.Save();
                return defaults;
            }

            var json = File.ReadAllText(ConfigPath);

            return JsonSerializer.Deserialize<AppConfig>(
                       json,
                       new JsonSerializerOptions
                       {
                           PropertyNameCaseInsensitive = true
                       })
                   ?? new AppConfig();
        }
        catch
        {
            return new AppConfig();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(ConfigDirectory);

        var json = JsonSerializer.Serialize(
            this,
            new JsonSerializerOptions
            {
                WriteIndented = true
            });

        File.WriteAllText(ConfigPath, json);
    }

    public bool HasValidApplicationId()
    {
        var value = DiscordApplicationId?.Trim();

        return !string.IsNullOrWhiteSpace(value)
            && value != "PUT_YOUR_DISCORD_APPLICATION_ID_HERE"
            && value.All(char.IsDigit)
            && value.Length >= 15;
    }

    public void Normalize()
    {
        // Keep project/home transitions responsive. Existing v0.4/v0.5
        // configs that still contain 1500 ms are automatically brought down.
        PollIntervalMs = Math.Clamp(
            PollIntervalMs,
            350,
            750);

        DetailsText =
            string.IsNullOrWhiteSpace(DetailsText)
                ? "Editing in CapCut"
                : DetailsText.Trim();

        ExportDetailsText =
            string.IsNullOrWhiteSpace(ExportDetailsText)
                ? "Exporting in CapCut"
                : ExportDetailsText.Trim();

        PreparingExportText =
            string.IsNullOrWhiteSpace(PreparingExportText)
                ? "Preparing export"
                : PreparingExportText.Trim();

        HiddenProjectText =
            string.IsNullOrWhiteSpace(HiddenProjectText)
                ? "Editing a project"
                : HiddenProjectText.Trim();

        BrowsingText =
            string.IsNullOrWhiteSpace(BrowsingText)
                ? "Browsing projects"
                : BrowsingText.Trim();

        BrowsingStateText =
            string.IsNullOrWhiteSpace(BrowsingStateText)
                ? "No project open"
                : BrowsingStateText.Trim();

        DraftRoots = DraftRoots
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        ExportRoots = ExportRoots
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

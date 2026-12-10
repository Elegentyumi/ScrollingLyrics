using System.IO;
using System.Text.Json;

namespace ScrollingLyrics;

public class AppSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double FontSize { get; set; } = 40;
    public int LineCount { get; set; } = 2;
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public string CurrentFillColor { get; set; } = "#FF66D3FF";
    public string CurrentBaseColor { get; set; } = "#FFFAFAFA";
    public string OtherColor { get; set; } = "#96FFFFFF";
    public string OutlineColor { get; set; } = "#B4000000";
    public string BackColor { get; set; } = "#00000000";
    public double LineSpacing { get; set; } = 1.42;
    public double? WindowWidth { get; set; }
    public int LyricOffsetMs { get; set; }
    public bool IsLocked { get; set; }
    public bool ShowTranslation { get; set; } = true;
    public string Alignment { get; set; } = "Center";
    public double TiltAngle { get; set; }
    public double SuckIn { get; set; }
}

public static class SettingsStore
{
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options)); }
        catch { }
    }
}

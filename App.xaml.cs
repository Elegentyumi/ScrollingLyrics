using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;

namespace ScrollingLyrics;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--selftest"))
        {
            RunSelfTest();
            Shutdown();
            return;
        }

        var window = new MainWindow(demo: e.Args.Contains("--demo"));
        MainWindow = window;
        window.Show();
    }

    private static void RunSelfTest()
    {
        var log = new StringBuilder();
        var service = new LyricsService();
        var tracks = new (string Title, string Artist, int DurationMs)[]
        {
            ("起风了", "买辣椒也用券", 325000),
            ("我记得", "赵雷", 300000),
        };
        foreach (var (title, artist, duration) in tracks)
        {
            try
            {
                var lines = Task.Run(() => service.GetLyricsAsync(title, artist, duration)).GetAwaiter().GetResult();
                log.AppendLine(lines is null ? $"[{title}] RESULT: null (search/fetch failed)" : $"[{title}] RESULT: {lines.Count} lines");
                if (lines is not null)
                {
                    foreach (var l in lines.Take(6))
                        log.AppendLine($"[{l.StartMs,7}-{l.EndMs,7}] {(l.Syllables is null ? "line" : $"syl{l.Syllables.Count}")} | {l.Text} | {l.Translation}");
                }
            }
            catch (Exception ex)
            {
                log.AppendLine($"[{title}] EXCEPTION: {ex.Message}");
            }
        }
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest.log"), log.ToString()); } catch { }
    }

    public static void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "log.txt"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex) is Color color) return color;
            }
            catch { }
        }
        return fallback;
    }
}

using System.Text.RegularExpressions;
using Lyricify.Lyrics.Helpers;
using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Searchers;
using Lyricify.Lyrics.Searchers.Helpers;

namespace ScrollingLyrics;

public class RenderSyllable
{
    public string Text = "";
    public int StartMs;
    public int EndMs;
}

public class RenderLine
{
    public string Text = "";
    public string? Translation;
    public int StartMs;
    public int EndMs;
    public List<RenderSyllable>? Syllables;
}

public class LyricsService
{
    private readonly Dictionary<string, (List<RenderLine>? Lines, int? DurationMs)> _cache = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    // 网易云搜索结果里的曲长，给 SmtcService 做单曲循环回绕的兜底
    public int? LastDurationMs { get; private set; }

    public async Task<List<RenderLine>?> GetLyricsAsync(string title, string artist, int? durationMs)
    {
        var key = title + "\u0001" + artist;
        if (_cache.TryGetValue(key, out var cached))
        {
            LastDurationMs = cached.DurationMs;
            return cached.Lines;
        }

        await _gate.WaitAsync();
        try
        {
            if (_cache.TryGetValue(key, out cached))
            {
                LastDurationMs = cached.DurationMs;
                return cached.Lines;
            }
            var (lines, matchedDuration) = await FetchAsync(title, artist, durationMs);
            _cache[key] = (lines, matchedDuration);
            LastDurationMs = matchedDuration;
            return lines;
        }
        finally { _gate.Release(); }
    }

    private static async Task<(List<RenderLine>? Lines, int? DurationMs)> FetchAsync(string title, string artist, int? durationMs)
    {
        try
        {
            var artists = artist
                .Split(new[] { '/', ',', '、', ';', '／', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(a => a.Length > 0)
                .ToList();
            if (artists.Count == 0) artists.Add(artist);

            var track = new TrackMultiArtistMetadata
            {
                Title = title,
                Artists = artists,
                DurationMs = durationMs,
            };

            var match = await SearchHelper.Search(track, Searchers.Netease, CompareHelper.MatchType.Medium)
                        ?? await SearchHelper.Search(track, Searchers.Netease, CompareHelper.MatchType.Low);
            if (match is not NeteaseSearchResult { Id: { Length: > 0 } songId } netease) return (null, null);
            var matchedDuration = netease.DurationMs;

            var api = new Lyricify.Lyrics.Providers.Web.Netease.Api();
            Lyricify.Lyrics.Providers.Web.Netease.LyricResult? primary = null, secondary = null;
            try { primary = await api.GetLyricNew(songId); } catch { }
            try { secondary = await api.GetLyric(songId); } catch { }
            if (primary is null && secondary is null) return (null, null);
            if ((primary?.Nolyric ?? true) && (secondary?.Nolyric ?? true)) return (null, null);

            string? FirstNonEmpty(params string?[] values)
                => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

            var yrc = FirstNonEmpty(primary?.Yrc?.Lyric, secondary?.Yrc?.Lyric);
            var lrc = FirstNonEmpty(primary?.Lrc?.Lyric, secondary?.Lrc?.Lyric);
            var tlyric = FirstNonEmpty(primary?.Tlyric?.Lyric, secondary?.Tlyric?.Lyric);

            List<ILineInfo>? lines = null;
            if (!string.IsNullOrWhiteSpace(yrc))
            {
                try { lines = ParseHelper.ParseLyrics(yrc, LyricsRawTypes.Yrc)?.Lines; }
                catch { }
            }
            if ((lines is null || lines.Count == 0) && !string.IsNullOrWhiteSpace(lrc))
            {
                try { lines = ParseHelper.ParseLyrics(lrc, LyricsRawTypes.Lrc)?.Lines; }
                catch { }
            }
            if (lines is null || lines.Count == 0) return (null, null);

            var translations = new Dictionary<int, string>();
            if (!string.IsNullOrWhiteSpace(tlyric))
            {
                try
                {
                    var tdata = ParseHelper.ParseLyrics(tlyric, LyricsRawTypes.Lrc);
                    foreach (var l in tdata?.Lines ?? new List<ILineInfo>())
                        if (l.StartTime is int ts && !string.IsNullOrWhiteSpace(l.Text))
                            translations[ts] = l.Text.Trim();
                }
                catch { }
            }

            var creditsRegex = new Regex(
                @"^(作词|作曲|编曲|制作人?|词|曲|演唱|原唱|歌手|混音|母带|录音|和声|吉他|贝斯|鼓|键盘|弦乐|管乐|策划|出品|监制|统筹|发行|词曲|Lyrics?|Composer|Arranger|Producer|Mixed|Mastered)\s*[:：]",
                RegexOptions.IgnoreCase);
            var creditsKeyword = new Regex(
                @"版权管理|未经许可|不得翻唱|词版权|曲版权|ISRC|出品[:：]|制作[:：]|发行[:：]|营销[:：]|统筹[:：]",
                RegexOptions.IgnoreCase);
            var bracketOnly = new Regex(@"^\[[^\]]{0,24}\]$");

            var list = new List<RenderLine>();
            foreach (var line in lines)
            {
                if (line.StartTime is not int start || start < 0) continue;
                var text = (line.Text ?? "").Trim();
                if (text.Length == 0) continue;
                if (bracketOnly.IsMatch(text) || creditsRegex.IsMatch(text) || creditsKeyword.IsMatch(text)) continue;

                List<RenderSyllable>? syllables = null;
                if (line is SyllableLineInfo { Syllables: { Count: > 0 } } sl)
                {
                    syllables = sl.Syllables
                        .Where(s => s.EndTime > s.StartTime && !string.IsNullOrEmpty(s.Text))
                        .Select(s => new RenderSyllable { Text = s.Text, StartMs = s.StartTime, EndMs = s.EndTime })
                        .ToList();
                    if (syllables.Count == 0) syllables = null;
                }

                var end = line.EndTime ?? 0;
                if (syllables is { Count: > 0 }) end = Math.Max(end, syllables[^1].EndMs);

                list.Add(new RenderLine { Text = text, StartMs = start, EndMs = end, Syllables = syllables });
            }

            if (list.Count == 0) return (null, null);
            list.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));

            for (int i = 0; i < list.Count; i++)
            {
                var line = list[i];
                if (line.EndMs <= line.StartMs)
                    line.EndMs = i + 1 < list.Count ? Math.Max(list[i + 1].StartMs, line.StartMs + 1500) : line.StartMs + 5000;
                if (line.Translation is null && translations.TryGetValue(line.StartMs, out var tr))
                    line.Translation = tr;
            }

            return (list, matchedDuration);
        }
        catch (Exception ex)
        {
            App.Log("lyrics fetch failed: " + ex);
            return (null, null);
        }
    }
}

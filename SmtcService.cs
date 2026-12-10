using Windows.Media.Control;

namespace ScrollingLyrics;

public class SongInfo
{
    public string Title = "";
    public string Artist = "";
    public int? DurationMs;
    public string Source = "";
    public string Key => Title + "\u0001" + Artist;
}

public class SmtcService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string _lastKey = "";

    private bool _playing;
    private double _posMs;
    private DateTime _posAnchorUtc;

    private double _lastReportedMs = double.NaN;
    private DateTime _lastReportedChangeUtc = DateTime.MinValue;
    private bool _fallbackMode;

    // 单曲循环：曲长（0 = 未知）。SMTC 自己给时长时优先用它，否则用歌词搜索结果的曲长做回绕兜底
    private int _durationMs;
    private bool _durationFromSmtc;

    public SongInfo? Current { get; private set; }
    public bool HasSession => _session is not null;
    public bool IsPlaying => _playing;
    public event Action<SongInfo?>? TrackChanged;

    public async Task TogglePlayPauseAsync()
    {
        var s = _session;
        if (s is null) return;
        try { await s.TryTogglePlayPauseAsync(); }
        catch (Exception ex) { App.Log("toggle play/pause failed: " + ex.Message); }
    }

    public async Task SkipNextAsync()
    {
        var s = _session;
        if (s is null) return;
        try { await s.TrySkipNextAsync(); }
        catch (Exception ex) { App.Log("skip next failed: " + ex.Message); }
    }

    public async Task SkipPreviousAsync()
    {
        var s = _session;
        if (s is null) return;
        try { await s.TrySkipPreviousAsync(); }
        catch (Exception ex) { App.Log("skip previous failed: " + ex.Message); }
    }

    public double PositionMs => _playing
        ? _posMs + (DateTime.UtcNow - _posAnchorUtc).TotalMilliseconds
        : _posMs;

    public void SetTrackDuration(int ms)
    {
        if (_durationFromSmtc) return;
        _durationMs = ms > 1000 ? ms : 0;
        App.Log($"duration from lyrics search: {_durationMs} ms");
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception ex)
        {
            App.Log("SMTC init failed: " + ex.Message);
        }
        try { PickSession(); } catch { }
        _ = Task.Run(PollLoopAsync);
    }

    private void PickSession()
    {
        var manager = _manager;
        if (manager is null) return;

        GlobalSystemMediaTransportControlsSession? target = null;
        try
        {
            foreach (var s in manager.GetSessions())
            {
                var id = (s.SourceAppUserModelId ?? "").ToLowerInvariant();
                if (id.Contains("cloudmusic") || id.Contains("netease"))
                {
                    target = s;
                    break;
                }
            }
            target ??= manager.GetCurrentSession();
        }
        catch { }

        if (target is null)
        {
            if (_session is not null)
            {
                _session = null;
                Current = null;
                _lastKey = "";
                ResetClock(0, playing: false);
                try { TrackChanged?.Invoke(null); } catch { }
            }
            return;
        }

        if (!ReferenceEquals(target, _session))
        {
            _session = target;
            ResetClock(0, playing: false);
        }
    }

    private void ResetClock(double posMs, bool playing)
    {
        _posMs = Math.Max(0, posMs);
        _posAnchorUtc = DateTime.UtcNow;
        _playing = playing;
        _lastReportedMs = double.NaN;
        _lastReportedChangeUtc = DateTime.MinValue;
        _fallbackMode = false;
        _durationMs = 0;
        _durationFromSmtc = false;
    }

    private async Task PollLoopAsync()
    {
        while (true)
        {
            await Task.Delay(400);
            try
            {
                var session = _session;
                if (session is null)
                {
                    PickSession();
                    continue;
                }
                SamplePlayback(session);
                await RefreshMediaAsync();
            }
            catch { }
        }
    }

    // 有些播放器（如网易云）的 SMTC 时间线永远为 0，检测到停滞时改用本地时钟推进
    private void SamplePlayback(GlobalSystemMediaTransportControlsSession session)
    {
        GlobalSystemMediaTransportControlsSessionPlaybackStatus? status = null;
        double reported = double.NaN;
        try { status = session.GetPlaybackInfo()?.PlaybackStatus; } catch { }
        if (status is null) return;
        try { reported = Math.Max(0, session.GetTimelineProperties().Position.TotalMilliseconds); } catch { }

        var playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var now = DateTime.UtcNow;
        var current = PositionMs;

        if (!playing)
        {
            if (_playing)
            {
                _posMs = current;
                _posAnchorUtc = now;
            }
            _playing = false;
            return;
        }

        if (!_playing)
        {
            _playing = true;
            _posAnchorUtc = now;
            if (!_fallbackMode && !double.IsNaN(reported))
            {
                _posMs = reported;
                _lastReportedMs = reported;
                _lastReportedChangeUtc = now;
            }
            return;
        }

        if (!double.IsNaN(reported))
        {
            var changed = double.IsNaN(_lastReportedMs) || Math.Abs(reported - _lastReportedMs) > 40;
            if (changed)
            {
                var jump = Math.Abs(reported - current);
                _lastReportedMs = reported;
                _lastReportedChangeUtc = now;
                if (jump > 1500)
                {
                    _posMs = reported;
                    _posAnchorUtc = now;
                    _fallbackMode = false;
                }
            }
            else if (!_fallbackMode && (now - _lastReportedChangeUtc).TotalSeconds > 2.5)
            {
                _fallbackMode = true;
                App.Log($"SMTC timeline stalled at {reported:0} ms (session={session.SourceAppUserModelId}), using local clock");
            }
        }
        else if (!_fallbackMode)
        {
            _fallbackMode = true;
            App.Log("SMTC timeline unavailable, using local clock");
        }

        // 单曲循环兜底：本地时钟走过曲长就按整圈回绕，保留零头，多圈不累积漂移
        if (_fallbackMode && _durationMs > 1000)
        {
            var wrapped = PositionMs;
            if (wrapped >= _durationMs)
            {
                var loops = Math.Floor(wrapped / _durationMs);
                _posMs = wrapped - loops * _durationMs;
                _posAnchorUtc = now;
                App.Log($"local clock wrapped {wrapped:0} -> {_posMs:0} ms (duration={_durationMs}, loop {loops:0})");
            }
        }
    }

    private async Task RefreshMediaAsync()
    {
        var session = _session;
        if (session is null) return;
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            var info = new SongInfo
            {
                Title = props?.Title ?? "",
                Artist = props?.Artist ?? "",
                Source = session.SourceAppUserModelId ?? "",
            };
            var timeline = session.GetTimelineProperties();
            var durationMs = (timeline.EndTime - timeline.StartTime).TotalMilliseconds;
            if (durationMs is > 20000 and < 7200000)
            {
                info.DurationMs = (int)durationMs;
                _durationMs = (int)durationMs;
                _durationFromSmtc = true;
            }

            Current = info;
            if (info.Key != _lastKey)
            {
                _lastKey = info.Key;
                ResetClock(0, _playing);
                if (info.DurationMs is int d)
                {
                    _durationMs = d;
                    _durationFromSmtc = true;
                }
                try { TrackChanged?.Invoke(info); } catch { }
            }
        }
        catch { }
    }
}

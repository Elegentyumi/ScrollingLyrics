using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace ScrollingLyrics;

public class LyricsCanvas : FrameworkElement
{
    public AppSettings Settings = new();
    public Func<double>? PositionProvider;
    public Func<bool>? HasSessionProvider;

    private List<RenderLine>? _lines;
    private string _status = "等待音乐播放…";
    private int _currentIndex = -2;
    private double _scrollPos = 0, _scrollFrom = 0, _scrollTarget = 0, _animStartMs = -1e9;
    private bool _animating;
    private bool _renderHooked;
    private double _lastFrameKey = double.NaN;
    private int _version;
    private Typeface? _typeface;
    private readonly Dictionary<(RenderLine Line, int SizeKey), List<CachedPiece>> _cache = new();

    private sealed class CachedPiece
    {
        public FormattedText Text = null!;
        public Geometry Geometry = null!;
        public double Advance;
        public double Height;
    }

    public bool HasTranslation => Settings.ShowTranslation && _lines?.Exists(l => !string.IsNullOrEmpty(l.Translation)) == true;

    public double SlotHeight => Settings.FontSize * (Settings.LineSpacing + (HasTranslation ? 0.62 : 0));

    private static double NowMs => Environment.TickCount64;

    private bool InsetActive => Settings.SuckIn > 0.001 && Settings.Alignment is "Left" or "Right";

    // 吸入透视：返回把画布坐标 (px,py) 附近映射到透视画面上的局部线性矩阵
    private Matrix InsetMatrix(double px, double py)
    {
        var p = Settings.SuckIn;
        var w = ActualWidth;
        var cy = ActualHeight / 2;
        var nearLeft = Settings.Alignment != "Right";
        var u = Math.Clamp(nearLeft ? px / w : 1 - px / w, 0, 1); // 距近侧边缘的比例
        var a = 1 - 1.2 * p * u;                                // 水平压缩
        var d = 1 - p * u;                                      // 纵向收拢
        var c = (nearLeft ? -1 : 1) * (py - cy) * p / w;        // 纵深造成的斜切
        var x0 = nearLeft ? w * u * (1 - 0.6 * p * u) : w - w * u * (1 - 0.6 * p * u);
        var y0 = cy + (py - cy) * d;
        return new Matrix(a, c, 0, d, x0 - a * px, y0 - c * px - d * py);
    }

    private double InsetFade(double px)
    {
        var nearLeft = Settings.Alignment != "Right";
        var u = Math.Clamp(nearLeft ? px / ActualWidth : 1 - px / ActualWidth, 0, 1);
        return 1 - 0.5 * Settings.SuckIn * u;
    }

    private Typeface CurrentTypeface => _typeface ??= new Typeface(
        new FontFamily(string.IsNullOrWhiteSpace(Settings.FontFamily) ? "Microsoft YaHei UI" : Settings.FontFamily),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public void SetLines(List<RenderLine>? lines, string? status = null)
    {
        _lines = lines;
        _status = status ?? (lines is null ? "未找到歌词" : "");
        _currentIndex = -2;
        _scrollPos = _scrollFrom = _scrollTarget = 0;
        _animating = false;
        _cache.Clear();
        _version++;
        InvalidateVisual();
    }

    public void SetStatus(string status)
    {
        _status = status;
        _version++;
        InvalidateVisual();
    }

    public void OnSettingsChanged()
    {
        _typeface = null;
        _cache.Clear();
        _version++;
        InvalidateVisual();
    }

    private void HookRender()
    {
        if (_renderHooked) return;
        _renderHooked = true;
        CompositionTarget.Rendering += (_, _) =>
        {
            if (_lines is null || _lines.Count == 0) return;
            if (!_animating)
            {
                var pos = PositionProvider?.Invoke() ?? 0;
                var key = pos + _scrollPos * 100 + _version * 1e9;
                if (key == _lastFrameKey) return;
                _lastFrameKey = key;
            }
            InvalidateVisual();
        };
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _cache.Clear();
        _version++;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        HookRender();

        var pos = Math.Max(0, (PositionProvider?.Invoke() ?? 0) + Settings.LyricOffsetMs);
        var idx = FindIndex(pos);
        UpdateScroll(idx);

        if (_lines is null || _lines.Count == 0)
        {
            DrawStatus(dc);
            return;
        }
        if (ActualWidth < 10 || ActualHeight < 10) return;

        var slotH = SlotHeight;
        const double topPad = 8;
        var count = Settings.LineCount switch { 1 or 2 or 3 or 5 or 6 or 7 or 8 or 9 => Settings.LineCount, _ => 3 };
        var mid = count switch { 1 or 2 => 0, 3 => 1, _ => 2 };
        // 歌词块顶部位置：开头从第 0 行起排满、结尾停在最后 count 行，两端只逐行推进不滚动
        var blockTop = Math.Clamp(_scrollPos - mid, 0, Math.Max(0, _lines.Count - count));
        var baseIdx = (int)Math.Floor(blockTop);
        var frac = blockTop - baseIdx;

        var tiltAngle = Math.Clamp(Settings.TiltAngle, -60, 60);
        var tilted = Math.Abs(tiltAngle) > 0.01;
        if (tilted)
        {
            // 俯视旋转：整块歌词作为同一平面绕画布中心转动，保证各行严格平行
            var rad = tiltAngle * Math.PI / 180;
            var sin = Math.Sin(rad);
            var cos = Math.Cos(rad);
            var ccx = ActualWidth / 2;
            var ccy = ActualHeight / 2;
            var squash = 0.55 * Math.Abs(sin);
            dc.PushTransform(new MatrixTransform(new Matrix(
                cos, -sin * 0.7,
                0, 1 - squash,
                ccx * (1 - cos), ccy * squash + ccx * sin * 0.7)));
        }

        // 吸入开启时按透视块的真实边界裁剪（近侧全高、远侧按压缩后的高度收窄），
        // 防止滚动用的"多出一行"在远侧被拉进窗口露出一点
        PathGeometry? insetClip = null;
        if (InsetActive)
        {
            var p = Settings.SuckIn;
            var nearLeft = Settings.Alignment != "Right";
            var cy = ActualHeight / 2;
            const int segs = 24;

            Point Edge(double u, bool bottom)
            {
                var x = nearLeft
                    ? ActualWidth * u * (1 - 0.6 * p * u)
                    : ActualWidth - ActualWidth * u * (1 - 0.6 * p * u);
                var d = 1 - p * u;
                return new Point(x, bottom ? cy + ActualHeight * d / 2 : cy - ActualHeight * d / 2);
            }

            var figure = new PathFigure { StartPoint = Edge(0, false), IsClosed = true, IsFilled = true };
            for (var k = 1; k <= segs; k++) figure.Segments.Add(new LineSegment(Edge((double)k / segs, false), true));
            for (var k = segs; k >= 0; k--) figure.Segments.Add(new LineSegment(Edge((double)k / segs, true), true));
            insetClip = new PathGeometry();
            insetClip.Figures.Add(figure);
            dc.PushClip(insetClip);
        }

        for (var slot = 0; slot <= count; slot++)
        {
            if (slot == count && frac < 0.001) break; // 静止时不画滚动用的一行备用歌词
            var i = baseIdx + slot;
            if (i < 0 || i >= _lines.Count) continue;
            var y = topPad + (slot - frac) * slotH;
            if (y > ActualHeight) break;
            if (y + slotH < -4) continue;
            DrawLine(dc, i, y, slotH, pos);
        }

        if (insetClip is not null) dc.Pop();
        if (tilted) dc.Pop();
    }

    private int FindIndex(double pos)
    {
        var lines = _lines;
        if (lines is null || lines.Count == 0) return -2;
        if (pos < lines[0].StartMs) return -1;

        int lo = 0, hi = lines.Count - 1, ans = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].StartMs <= pos) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return ans;
    }

    private void UpdateScroll(int idx)
    {
        if (_lines is null || _lines.Count == 0) return;

        var target = idx <= -1 ? -1 : idx;
        if (Math.Abs(target - _scrollTarget) > 0.001)
        {
            var jump = Math.Abs(target - _scrollPos);
            _scrollTarget = target;
            if (jump > 2.5)
            {
                _scrollPos = target;
                _animating = false;
            }
            else
            {
                _scrollFrom = _scrollPos;
                _animStartMs = NowMs;
                _animating = true;
            }
        }

        if (_animating)
        {
            var t = Math.Clamp((NowMs - _animStartMs) / 380.0, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3);
            _scrollPos = _scrollFrom + (_scrollTarget - _scrollFrom) * eased;
            if (t >= 1)
            {
                _animating = false;
                _scrollPos = _scrollTarget;
            }
        }

        _currentIndex = idx;
    }

    private void DrawLine(DrawingContext dc, int index, double y, double slotH, double pos)
    {
        var line = _lines![index];
        var dist = Math.Abs(index - _scrollPos);
        var weight = Math.Clamp(1 - dist, 0, 1);
        var otherSize = Math.Max(12, Settings.FontSize * 0.66);
        var fs = otherSize + (Settings.FontSize - otherSize) * weight;
        var isCurrent = index == _currentIndex && dist < 0.75;
        const byte alpha = 255;

        var pieces = GetPieces(line, fs);
        var totalW = pieces.Sum(p => p.Advance);
        if (totalW < 1) return;

        var avail = Math.Max(80, ActualWidth - 28);
        if (totalW > avail)
        {
            fs *= avail / totalW;
            pieces = GetPieces(line, fs);
            totalW = pieces.Sum(p => p.Advance);
        }

        var x = Settings.Alignment switch
        {
            "Left" => 14,
            "Right" => ActualWidth - 14 - totalW,
            _ => (ActualWidth - totalW) / 2,
        };
        var hasTr = !string.IsNullOrEmpty(line.Translation);
        var centerY = y + slotH / 2 - (HasTranslation && hasTr ? Settings.FontSize * 0.20 : 0);

        var outlineColor = Mul(App.ParseColor(Settings.OutlineColor, Colors.Black), alpha);
        var pen = new Pen(new SolidColorBrush(outlineColor), Math.Max(1.2, fs * 0.06)) { LineJoin = PenLineJoin.Round };
        var baseColor = Mul(App.ParseColor(isCurrent ? Settings.CurrentBaseColor : Settings.OtherColor, Colors.White), alpha);
        var baseBrush = new SolidColorBrush(baseColor);
        var hiBrush = new SolidColorBrush(App.ParseColor(Settings.CurrentFillColor, Colors.DeepSkyBlue));

        var warp = InsetActive;

        var cx = x;
        foreach (var p in pieces)
        {
            if (warp) dc.PushTransform(new MatrixTransform(InsetMatrix(cx + p.Advance / 2, centerY)));
            dc.PushTransform(new TranslateTransform(cx, centerY - p.Height / 2));
            if (warp)
            {
                var pa = (byte)(alpha * InsetFade(cx + p.Advance / 2));
                if (outlineColor.A > 0)
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Mul(App.ParseColor(Settings.OutlineColor, Colors.Black), pa)), pen.Thickness) { LineJoin = PenLineJoin.Round }, p.Geometry);
                dc.DrawGeometry(new SolidColorBrush(Mul(baseColor, pa)), null, p.Geometry);
            }
            else
            {
                if (outlineColor.A > 0) dc.DrawGeometry(null, pen, p.Geometry);
                dc.DrawGeometry(baseBrush, null, p.Geometry);
            }
            dc.Pop();
            if (warp) dc.Pop();
            cx += p.Advance;
        }

        // 只有当前句逐字推进高亮；已唱完的行不再变色，和未唱的行同色
        if (isCurrent)
        {
            var progressPx = ComputeProgressPx(line, pieces, totalW, pos);
            if (progressPx > 0.5)
            {
                cx = x;
                foreach (var p in pieces)
                {
                    // progressPx 从行首算起，cx 是绝对坐标，必须减去行左边距 x 才是本字内的进度
                    var localProgress = progressPx - (cx - x);
                    if (localProgress <= 0) break;
                    var partial = localProgress < p.Advance + 2;
                    if (warp) dc.PushTransform(new MatrixTransform(InsetMatrix(cx + p.Advance / 2, centerY)));
                    dc.PushTransform(new TranslateTransform(cx, centerY - p.Height / 2));
                    if (partial) dc.PushClip(new RectangleGeometry(new Rect(-2, -p.Height, localProgress + 2, p.Height * 3)));
                    dc.DrawGeometry(hiBrush, null, p.Geometry);
                    if (partial) dc.Pop();
                    dc.Pop();
                    if (warp) dc.Pop();
                    cx += p.Advance;
                }
            }
        }

        if (hasTr && weight > 0.25 && Settings.ShowTranslation)
        {
            var tfs = Math.Max(11, Settings.FontSize * 0.34);
            var tBrush = new SolidColorBrush(Mul(App.ParseColor(Settings.OtherColor, Colors.White), (byte)Math.Min((int)alpha, 215)));
            var tft = new FormattedText(line.Translation!, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
                CurrentTypeface, tfs, tBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (tft.Width > avail) tft = new FormattedText(line.Translation!, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
                CurrentTypeface, tfs * avail / tft.Width, tBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var tx = Settings.Alignment switch
            {
                "Left" => 14,
                "Right" => ActualWidth - 14 - tft.Width,
                _ => (ActualWidth - tft.Width) / 2,
            };
            var ty = centerY + Settings.FontSize * 0.60;
            if (warp) dc.PushTransform(new MatrixTransform(InsetMatrix(tx + tft.Width / 2, ty + tft.Height / 2)));
            dc.DrawText(tft, new Point(tx, ty));
            if (warp) dc.Pop();
        }
    }

    // 按字逐个累加实际宽度：唱完一个字就填满它的宽度，保证唱完时高亮正好走到行尾
    private static double ComputeProgressPx(RenderLine line, List<CachedPiece> pieces, double totalW, double pos)
    {
        if (totalW <= 0) return 0;
        if (line.Syllables is { Count: > 0 } syllables && syllables.Count == pieces.Count)
        {
            if (pos <= line.StartMs) return 0;
            if (pos >= line.EndMs) return totalW;
            double acc = 0;
            for (var i = 0; i < syllables.Count; i++)
            {
                var s = syllables[i];
                if (pos >= s.EndMs) { acc += pieces[i].Advance; continue; }
                if (pos > s.StartMs)
                {
                    var dur = Math.Max(1, s.EndMs - s.StartMs);
                    acc += pieces[i].Advance * (pos - s.StartMs) / dur;
                }
                break;
            }
            return Math.Clamp(acc, 0, totalW);
        }
        return Math.Clamp((pos - line.StartMs) / Math.Max(1.0, line.EndMs - line.StartMs), 0, 1) * totalW;
    }

    private List<CachedPiece> GetPieces(RenderLine line, double fs)
    {
        var key = (line, (int)Math.Round(fs * 10));
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var pieces = new List<CachedPiece>();
        if (line.Syllables is { Count: > 0 } syllables)
        {
            foreach (var s in syllables) pieces.Add(MakePiece(s.Text, fs));
        }
        else
        {
            pieces.Add(MakePiece(line.Text, fs));
        }

        if (_cache.Count > 400) _cache.Clear();
        _cache[key] = pieces;
        return pieces;
    }

    private CachedPiece MakePiece(string text, double fs)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            CurrentTypeface, fs, Brushes.White, dpi);
        var geo = ft.BuildGeometry(new Point(0, 0));
        return new CachedPiece
        {
            Text = ft,
            Geometry = geo,
            Advance = ft.WidthIncludingTrailingWhitespace,
            Height = ft.Height,
        };
    }

    private void DrawStatus(DrawingContext dc)
    {
        if (string.IsNullOrWhiteSpace(_status)) return;
        var fs = Math.Max(14, Settings.FontSize * 0.4);
        var brush = new SolidColorBrush(Mul(App.ParseColor(Settings.OtherColor, Colors.White), 210));
        var ft = new FormattedText(_status, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            CurrentTypeface, fs, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(Math.Max(8, (ActualWidth - ft.Width) / 2), Math.Max(4, (ActualHeight - ft.Height) / 2)));
    }

    private static Color Mul(Color c, byte alpha)
        => Color.FromArgb((byte)(c.A * alpha / 255), c.R, c.G, c.B);
}

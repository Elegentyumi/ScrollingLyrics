using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Color = System.Windows.Media.Color;

namespace ScrollingLyrics;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly LyricsService _lyricsService = new();
    private readonly SmtcService? _smtc;
    private readonly bool _demo;
    private CancellationTokenSource? _fetchCts;
    private MenuItem _fontHeader = null!;
    private MenuItem _boxHeader = null!;
    private MenuItem _offsetHeader = null!;
    private MenuItem _insetItem = null!;
    private readonly List<MenuItem> _lineItems = new();
    private readonly List<MenuItem> _fontItems = new();
    private readonly List<MenuItem> _tiltItems = new();
    private readonly List<MenuItem> _alignItems = new();
    private static readonly int[] LineCounts = { 1, 2, 3, 5, 6, 7, 8, 9 };
    private Stopwatch? _demoClock;
    private double _demoTotal = 1;

    private const double StripHeight = 36;
    private SizePanel? _sizePanel;

    public MainWindow(bool demo)
    {
        InitializeComponent();
        _demo = demo;
        _settings = SettingsStore.Load();
        if (!LineCounts.Contains(_settings.LineCount))
            _settings.LineCount = 3;
        if (_settings.Alignment is not ("Left" or "Center" or "Right"))
            _settings.Alignment = "Center";
        _settings.TiltAngle = Math.Clamp(_settings.TiltAngle, -60, 60);
        _settings.SuckIn = Math.Clamp(_settings.SuckIn, 0, 0.4);

        LyricsView.Settings = _settings;
        ApplyWindowBack();

        if (demo)
        {
            ControlStrip.Visibility = Visibility.Collapsed;
            SetupDemo();
        }
        else
        {
            _smtc = new SmtcService();
            _smtc.TrackChanged += OnTrackChanged;
            LyricsView.PositionProvider = () => _smtc.PositionMs;
            LyricsView.HasSessionProvider = () => _smtc.HasSession;
            _ = _smtc.StartAsync();

            PrevButton.Click += async (_, _) => { if (_smtc is not null) await _smtc.SkipPreviousAsync(); };
            PlayPauseButton.Click += async (_, _) => { if (_smtc is not null) await _smtc.TogglePlayPauseAsync(); };
            NextButton.Click += async (_, _) => { if (_smtc is not null) await _smtc.SkipNextAsync(); };
            LockButton.Click += (_, _) => SetLocked(true);
            SizeButton.Click += (_, _) => ToggleSizePanel();

            var controlTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500),
            };
            controlTimer.Tick += (_, _) =>
            {
                var glyph = _smtc?.IsPlaying == true ? "⏸" : "▶";
                if (!Equals(PlayPauseButton.Content, glyph)) PlayPauseButton.Content = glyph;
            };
            controlTimer.Start();

            MouseEnter += (_, _) => ControlPanel.Opacity = 1;
            MouseLeave += (_, _) => ControlPanel.Opacity = 0;

            InitTray();
        }

        BuildContextMenu();
        RestorePosition();
        ApplySizeToWindow();
        UpdateInset();

        MouseLeftButtonDown += OnMouseLeftDown;
        MouseWheel += OnMouseWheel;
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) =>
        {
            if (_hwnd != IntPtr.Zero && _hotkeyRegistered) UnregisterHotKey(_hwnd, HotkeyId);
            _tray?.Dispose();
        };
    }

    private Forms.NotifyIcon? _tray;

    private void InitTray()
    {
        try
        {
            var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
            Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            var toggleItem = new Forms.ToolStripMenuItem("隐藏歌词");
            toggleItem.Click += (_, _) =>
            {
                if (IsVisible) { _sizePanel?.Close(); Hide(); }
                else Show();
                toggleItem.Text = IsVisible ? "隐藏歌词" : "显示歌词";
            };
            var lockItem = new Forms.ToolStripMenuItem("锁定 / 解锁");
            lockItem.Click += (_, _) => SetLocked(!_settings.IsLocked);
            var exitItem = new Forms.ToolStripMenuItem("退出");
            exitItem.Click += (_, _) => Application.Current.Shutdown();

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(toggleItem);
            menu.Items.Add(lockItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _tray = new Forms.NotifyIcon
            {
                Icon = icon,
                Text = "Scrolling Lyrics",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _tray.DoubleClick += (_, _) => { Show(); Activate(); };
            App.Log("tray icon created");
        }
        catch (Exception ex)
        {
            App.Log("tray init failed: " + ex.Message);
        }
    }

    private void ToggleSizePanel()
    {
        if (_sizePanel is { IsVisible: true })
        {
            _sizePanel.Close();
            return;
        }

        var panel = new SizePanel(_settings.FontSize, EffectiveWidth, _settings.TiltAngle, _settings.SuckIn * 100, _settings.Alignment) { Owner = this };
        _sizePanel = panel;

        panel.FontSizeLive += v =>
        {
            _settings.FontSize = Math.Round(v);
            _fontHeader.Header = $"当前: {_settings.FontSize:0}";
            ApplyVisualSettings();
            ApplySizeToWindow();
            if (_settings.WindowWidth is null) panel.Sync(_settings.FontSize, Width, _settings.TiltAngle, _settings.SuckIn * 100, _settings.Alignment);
        };
        panel.TiltLive += v =>
        {
            _settings.TiltAngle = Math.Round(v);
            UpdateTiltChecks();
            ApplyVisualSettings();
        };
        panel.InsetLive += v =>
        {
            _settings.SuckIn = Math.Clamp(v / 100, 0, 0.4);
            UpdateInset();
        };
        panel.AlignmentLive += v =>
        {
            _settings.Alignment = v;
            UpdateAlignChecks();
            UpdateInset();
            ApplyVisualSettings();
            SettingsStore.Save(_settings);
        };
        panel.WidthLive += v =>
        {
            _settings.WindowWidth = Math.Round(v);
            ApplySizeToWindow();
            UpdateBoxHeader();
        };
        panel.AutoWidthRequested += () =>
        {
            _settings.WindowWidth = null;
            ApplySizeToWindow();
            UpdateBoxHeader();
            panel.Sync(_settings.FontSize, Width, _settings.TiltAngle, _settings.SuckIn * 100, _settings.Alignment);
            SettingsStore.Save(_settings);
            SavePosition();
        };
        panel.InteractionEnded += () =>
        {
            SettingsStore.Save(_settings);
            SavePosition();
        };
        panel.Closed += (_, _) =>
        {
            _sizePanel = null;
            HideSizeFrame();
            SettingsStore.Save(_settings);
            SavePosition();
        };

        ShowSizeFrame();
        panel.ShowNear(this);
    }

    private void SyncSizePanel()
    {
        if (_sizePanel is { IsVisible: true })
            _sizePanel.Sync(_settings.FontSize, EffectiveWidth, _settings.TiltAngle, _settings.SuckIn * 100, _settings.Alignment);
    }

    private double EffectiveWidth => double.IsFinite(Width) ? Width : 960;

    private void ShowSizeFrame()
    {
        SizeFrame.Visibility = Visibility.Visible;
        UpdateSizeLabel();
    }

    private void HideSizeFrame() => SizeFrame.Visibility = Visibility.Collapsed;

    private void UpdateSizeLabel() => SizeLabel.Text = $"{Width:0} × {Height:0}";

    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4C59;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int VkF10 = 0x79;

    private static readonly (uint Mods, uint Vk, string Name)[] HotkeyCandidates =
    {
        (ModControl | ModShift, (uint)'L', "Ctrl+Shift+L"),
        (ModControl | ModAlt, (uint)'L', "Ctrl+Alt+L"),
        (ModControl | ModAlt | ModShift, (uint)'L', "Ctrl+Alt+Shift+L"),
        (ModControl | ModAlt, VkF10, "Ctrl+Alt+F10"),
        (ModControl | ModAlt | ModShift, VkF10, "Ctrl+Alt+Shift+F10"),
    };

    private IntPtr _hwnd;
    private bool _hotkeyRegistered;
    private string _hotkeyName = "";

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        foreach (var (mods, vk, name) in HotkeyCandidates)
        {
            if (!RegisterHotKey(_hwnd, HotkeyId, mods, vk)) continue;
            _hotkeyRegistered = true;
            _hotkeyName = name;
            break;
        }

        App.Log($"unlock hotkey registered: {_hotkeyRegistered} ({_hotkeyName})");
        if (_hotkeyRegistered)
            LockButton.ToolTip = $"锁定歌词（鼠标穿透，{_hotkeyName} 解锁）";

        if (!_hotkeyRegistered && _settings.IsLocked)
        {
            // 注册不了热键就不能锁，否则将无法解锁
            _settings.IsLocked = false;
            SettingsStore.Save(_settings);
            App.Log("hotkey registration failed, auto unlocked");
        }
        ApplyLock();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            SetLocked(!_settings.IsLocked);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void SetLocked(bool locked)
    {
        _settings.IsLocked = locked;
        ApplyLock();
        SettingsStore.Save(_settings);
        App.Log(locked ? $"lyrics locked ({_hotkeyName} to unlock)" : "lyrics unlocked");
    }

    private void ApplyLock()
    {
        if (_hwnd == IntPtr.Zero) return;
        var exStyle = GetWindowLong(_hwnd, GwlExStyle);
        if (_settings.IsLocked)
        {
            if ((exStyle & WsExTransparent) == 0)
                SetWindowLong(_hwnd, GwlExStyle, exStyle | WsExTransparent);
            ControlPanel.Opacity = 0;
        }
        else if ((exStyle & WsExTransparent) != 0)
        {
            SetWindowLong(_hwnd, GwlExStyle, exStyle & ~WsExTransparent);
        }
    }

    private void OnTrackChanged(SongInfo? info)
    {
        Dispatcher.BeginInvoke(new Action(() => _ = ApplyTrackAsync(info)));
    }

    private async Task ApplyTrackAsync(SongInfo? info)
    {
        _fetchCts?.Cancel();

        if (info is null || string.IsNullOrWhiteSpace(info.Title))
        {
            LyricsView.SetLines(null, "等待音乐播放…");
            return;
        }

        var cts = new CancellationTokenSource();
        _fetchCts = cts;
        LyricsView.SetLines(null, $"正在搜索歌词…  {info.Title}");
        App.Log($"track: {info.Title} - {info.Artist} ({info.Source})");

        var lines = await _lyricsService.GetLyricsAsync(info.Title, info.Artist, info.DurationMs);
        if (cts.IsCancellationRequested) return;
        _smtc?.SetTrackDuration(_lyricsService.LastDurationMs ?? 0);

        if (lines is { Count: > 0 })
        {
            LyricsView.SetLines(lines);
            ApplySizeToWindow();
        }
        else
        {
            LyricsView.SetLines(null, $"未找到歌词  {info.Title} - {info.Artist}");
        }
    }

    private void ApplyWindowBack()
    {
        var back = App.ParseColor(_settings.BackColor, Colors.Transparent);
        // 透明窗口的空白像素不接收鼠标；给背景保留 1/255 不透明度，视觉上不可见但整框可悬停、可拖动
        if (back.A == 0) back = Color.FromArgb(1, back.R, back.G, back.B);
        Background = new SolidColorBrush(back);
    }

    private void ApplyVisualSettings()
    {
        ApplyWindowBack();
        LyricsView.OnSettingsChanged();
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();

        var sizePanelItem = new MenuItem { Header = "调整尺寸…" };
        sizePanelItem.Click += (_, _) => ToggleSizePanel();
        menu.Items.Add(sizePanelItem);

        var linesMenu = new MenuItem { Header = "歌词行数" };
        foreach (var i in LineCounts)
        {
            var count = i;
            var item = new MenuItem { Header = $"{i} 行", IsCheckable = true, IsChecked = _settings.LineCount == i };
            item.Click += (_, _) => { _settings.LineCount = count; UpdateLineChecks(); SaveAndResize(); };
            _lineItems.Add(item);
            linesMenu.Items.Add(item);
        }
        menu.Items.Add(linesMenu);

        var alignMenu = new MenuItem { Header = "对齐方式" };
        foreach (var (label, value) in new[] { ("居中", "Center"), ("左对齐", "Left"), ("右对齐", "Right") })
        {
            var v = value;
            var item = new MenuItem { Header = label, IsCheckable = true, Tag = v, IsChecked = _settings.Alignment == v };
            item.Click += (_, _) =>
            {
                _settings.Alignment = v;
                UpdateAlignChecks();
                UpdateInset();
                ApplyVisualSettings();
                SettingsStore.Save(_settings);
                SyncSizePanel();
            };
            _alignItems.Add(item);
            alignMenu.Items.Add(item);
        }
        menu.Items.Add(alignMenu);

        var tiltMenu = new MenuItem { Header = "3D 旋转" };
        foreach (var (label, angle) in new[] { ("关闭", 0.0), ("顺时针", -15.0), ("逆时针", 15.0) })
        {
            var a = angle;
            var item = new MenuItem { Header = label, IsCheckable = true };
            item.Click += (_, _) =>
            {
                _settings.TiltAngle = a;
                UpdateTiltChecks();
                ApplyVisualSettings();
                SettingsStore.Save(_settings);
                SyncSizePanel();
            };
            _tiltItems.Add(item);
            tiltMenu.Items.Add(item);
        }
        UpdateTiltChecks();
        menu.Items.Add(tiltMenu);

        _insetItem = new MenuItem { Header = "向屏幕内吸入", IsCheckable = true, IsChecked = _settings.SuckIn > 0.001 };
        _insetItem.Click += (_, _) =>
        {
            _settings.SuckIn = _insetItem.IsChecked ? 0.22 : 0;
            UpdateInset();
            SettingsStore.Save(_settings);
            SyncSizePanel();
        };
        menu.Items.Add(_insetItem);

        var sizeMenu = new MenuItem { Header = "字体大小" };
        _fontHeader = new MenuItem { Header = $"当前: {_settings.FontSize:0}", IsEnabled = false };
        sizeMenu.Items.Add(_fontHeader);
        sizeMenu.Items.Add(new Separator());
        var increase = new MenuItem { Header = "增大 (+2)" };
        increase.Click += (_, _) => ChangeFontSize(+2);
        var decrease = new MenuItem { Header = "减小 (-2)" };
        decrease.Click += (_, _) => ChangeFontSize(-2);
        sizeMenu.Items.Add(increase);
        sizeMenu.Items.Add(decrease);
        menu.Items.Add(sizeMenu);

        var fontMenu = new MenuItem { Header = "字体" };
        var fonts = new (string Display, string Family)[]
        {
            ("微软雅黑", "Microsoft YaHei UI"),
            ("等线", "DengXian"),
            ("黑体", "SimHei"),
            ("楷体", "KaiTi"),
            ("宋体", "SimSun"),
            ("仿宋", "FangSong"),
            ("幼圆", "YouYuan"),
            ("微软正黑", "Microsoft JhengHei UI"),
            ("Segoe UI", "Segoe UI"),
            ("Arial", "Arial"),
        };
        foreach (var (display, family) in fonts)
        {
            var selected = family;
            var item = new MenuItem { Header = display, IsCheckable = true, IsChecked = _settings.FontFamily == selected };
            item.Click += (_, _) =>
            {
                _settings.FontFamily = selected;
                UpdateFontChecks();
                ApplyVisualSettings();
                SettingsStore.Save(_settings);
            };
            _fontItems.Add(item);
            fontMenu.Items.Add(item);
        }
        menu.Items.Add(fontMenu);

        var boxMenu = new MenuItem { Header = "歌词框大小" };
        _boxHeader = new MenuItem { Header = $"当前宽度: {Width:0} px", IsEnabled = false };
        boxMenu.Items.Add(_boxHeader);
        boxMenu.Items.Add(new Separator());
        var wider = new MenuItem { Header = "变宽 (+80px)" };
        wider.Click += (_, _) => ChangeWindowWidth(+80);
        var narrower = new MenuItem { Header = "变窄 (-80px)" };
        narrower.Click += (_, _) => ChangeWindowWidth(-80);
        var autoWidth = new MenuItem { Header = "自动宽度" };
        autoWidth.Click += (_, _) =>
        {
            _settings.WindowWidth = null;
            ApplySizeToWindow();
            UpdateBoxHeader();
            SettingsStore.Save(_settings);
            SyncSizePanel();
        };
        boxMenu.Items.Add(wider);
        boxMenu.Items.Add(narrower);
        boxMenu.Items.Add(autoWidth);
        menu.Items.Add(boxMenu);

        var colorMenu = new MenuItem { Header = "颜色" };
        AddColorItem(colorMenu, "高亮颜色（已唱部分）", () => _settings.CurrentFillColor, v => _settings.CurrentFillColor = v);
        AddColorItem(colorMenu, "当前行颜色（未唱部分）", () => _settings.CurrentBaseColor, v => _settings.CurrentBaseColor = v);
        AddColorItem(colorMenu, "后续行颜色", () => _settings.OtherColor, v => _settings.OtherColor = v);
        AddColorItem(colorMenu, "描边颜色", () => _settings.OutlineColor, v => _settings.OutlineColor = v);
        var noOutline = new MenuItem { Header = "无描边" };
        noOutline.Click += (_, _) =>
        {
            _settings.OutlineColor = "#00000000";
            ApplyVisualSettings();
            SettingsStore.Save(_settings);
        };
        colorMenu.Items.Add(noOutline);
        AddColorItem(colorMenu, "背景颜色", () => _settings.BackColor, v => _settings.BackColor = v);
        var noBack = new MenuItem { Header = "无背景（全透明）" };
        noBack.Click += (_, _) =>
        {
            _settings.BackColor = "#00000000";
            ApplyVisualSettings();
            SettingsStore.Save(_settings);
        };
        colorMenu.Items.Add(noBack);

        var alphaMenu = new MenuItem { Header = "背景透明度" };
        foreach (var pct in new[] { 0, 10, 20, 30, 40, 50, 70 })
        {
            var p = pct;
            var item = new MenuItem { Header = $"{p}%" };
            item.Click += (_, _) =>
            {
                var c = App.ParseColor(_settings.BackColor, Colors.Black);
                _settings.BackColor = $"#{(byte)(p * 255 / 100):X2}{c.R:X2}{c.G:X2}{c.B:X2}";
                ApplyVisualSettings();
                SettingsStore.Save(_settings);
            };
            alphaMenu.Items.Add(item);
        }
        colorMenu.Items.Add(new Separator());
        colorMenu.Items.Add(alphaMenu);
        menu.Items.Add(colorMenu);

        var syncMenu = new MenuItem { Header = "歌词同步" };
        _offsetHeader = new MenuItem { Header = OffsetLabel(), IsEnabled = false };
        syncMenu.Items.Add(_offsetHeader);
        syncMenu.Items.Add(new Separator());
        var earlier = new MenuItem { Header = "提前 0.5 秒" };
        earlier.Click += (_, _) => ChangeOffset(+500);
        var later = new MenuItem { Header = "延后 0.5 秒" };
        later.Click += (_, _) => ChangeOffset(-500);
        var offsetReset = new MenuItem { Header = "偏移归零" };
        offsetReset.Click += (_, _) =>
        {
            _settings.LyricOffsetMs = 0;
            _offsetHeader.Header = OffsetLabel();
            SettingsStore.Save(_settings);
        };
        syncMenu.Items.Add(earlier);
        syncMenu.Items.Add(later);
        syncMenu.Items.Add(offsetReset);
        menu.Items.Add(syncMenu);

        var translationItem = new MenuItem { Header = "显示翻译", IsCheckable = true, IsChecked = _settings.ShowTranslation };
        translationItem.Click += (_, _) =>
        {
            _settings.ShowTranslation = translationItem.IsChecked;
            ApplySizeToWindow();
            SettingsStore.Save(_settings);
        };
        menu.Items.Add(translationItem);

        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = "重置位置" };
        reset.Click += (_, _) => ResetPosition();
        menu.Items.Add(reset);
        var exit = new MenuItem { Header = "退出" };
        exit.Click += (_, _) => Application.Current.Shutdown();
        menu.Items.Add(exit);

        ContextMenu = menu;
    }

    private void UpdateLineChecks()
    {
        for (var i = 0; i < _lineItems.Count; i++)
            _lineItems[i].IsChecked = _settings.LineCount == LineCounts[i];
    }

    private void UpdateTiltChecks()
    {
        if (_tiltItems.Count < 3) return;
        _tiltItems[0].IsChecked = Math.Abs(_settings.TiltAngle) < 0.01;
        _tiltItems[1].IsChecked = _settings.TiltAngle < -0.01;
        _tiltItems[2].IsChecked = _settings.TiltAngle > 0.01;
    }

    private void UpdateAlignChecks()
    {
        foreach (var item in _alignItems)
            item.IsChecked = _settings.Alignment == (string?)item.Tag;
    }

    private void UpdateInset()
    {
        if (_insetItem is null) return;
        var aligned = _settings.Alignment is "Left" or "Right";
        _insetItem.IsEnabled = aligned;
        _insetItem.IsChecked = aligned && _settings.SuckIn > 0.001;
    }

    private void UpdateFontChecks()
    {
        var fonts = new[]
        {
            "Microsoft YaHei UI", "DengXian", "SimHei", "KaiTi", "SimSun",
            "FangSong", "YouYuan", "Microsoft JhengHei UI", "Segoe UI", "Arial",
        };
        for (var i = 0; i < _fontItems.Count && i < fonts.Length; i++)
            _fontItems[i].IsChecked = _settings.FontFamily == fonts[i];
    }

    private void ChangeWindowWidth(double delta)
    {
        var current = double.IsFinite(Width) ? Width : 960;
        _settings.WindowWidth = Math.Clamp(Math.Round(current + delta), 360, 2400);
        ApplySizeToWindow();
        UpdateBoxHeader();
        SettingsStore.Save(_settings);
        SyncSizePanel();
    }

    private void UpdateBoxHeader()
    {
        if (_boxHeader is not null) _boxHeader.Header = $"当前宽度: {Width:0} px";
    }

    private string OffsetLabel() => $"偏移: {_settings.LyricOffsetMs:+0;-0;0} ms";

    private void ChangeOffset(int delta)
    {
        _settings.LyricOffsetMs += delta;
        _offsetHeader.Header = OffsetLabel();
        SettingsStore.Save(_settings);
    }

    private void ChangeFontSize(double delta)
    {
        _settings.FontSize = Math.Clamp(_settings.FontSize + delta, 16, 96);
        _fontHeader.Header = $"当前: {_settings.FontSize:0}";
        ApplyVisualSettings();
        SaveAndResize();
        SyncSizePanel();
    }

    private void SaveAndResize()
    {
        SettingsStore.Save(_settings);
        ApplySizeToWindow();
    }

    private void AddColorItem(MenuItem parent, string header, Func<string> get, Action<string> set)
    {
        var item = new MenuItem { Header = header + "…" };
        item.Click += (_, _) =>
        {
            using var dialog = new Forms.ColorDialog { FullOpen = true };
            var current = App.ParseColor(get(), Colors.White);
            dialog.Color = Drawing.Color.FromArgb(current.R, current.G, current.B);
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
            var alpha = current.A;
            set($"#{alpha:X2}{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            ApplyVisualSettings();
            SettingsStore.Save(_settings);
        };
        parent.Items.Add(item);
    }

    private void RestorePosition()
    {
        Left = _settings.Left ?? double.NaN;
        Top = _settings.Top ?? double.NaN;
    }

    private void ApplySizeToWindow()
    {
        var centerX = double.IsFinite(Left) ? Left + Width / 2 : double.NaN;
        var centerY = double.IsFinite(Top) ? Top + Height / 2 : double.NaN;

        var width = Math.Clamp(Math.Round(_settings.WindowWidth ?? _settings.FontSize * 26), 360, 2400);
        var height = Math.Max(80, (_demo ? 0 : StripHeight) + _settings.LineCount * LyricsView.SlotHeight + 14);

        Width = width;
        Height = height;

        if (double.IsFinite(centerX)) Left = centerX - width / 2;
        if (double.IsFinite(centerY)) Top = centerY - height / 2;
        ClampToScreen();
        if (SizeFrame.Visibility == Visibility.Visible) UpdateSizeLabel();
    }

    private void ClampToScreen()
    {
        var wa = SystemParameters.WorkArea;
        if (!double.IsFinite(Left)) Left = wa.Width / 2 - Width / 2;
        if (!double.IsFinite(Top)) Top = wa.Bottom - Height - 80;
        Left = Math.Clamp(Left, wa.Left, Math.Max(wa.Left, wa.Right - Width));
        Top = Math.Clamp(Top, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
    }

    private void ResetPosition()
    {
        Left = double.NaN;
        Top = double.NaN;
        ApplySizeToWindow();
        SavePosition();
    }

    private void SavePosition()
    {
        if (!double.IsFinite(Left) || !double.IsFinite(Top)) return;
        _settings.Left = Left;
        _settings.Top = Top;
        SettingsStore.Save(_settings);
    }

    private void OnMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        try { DragMove(); } catch { }
        SavePosition();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        ChangeFontSize(e.Delta > 0 ? 2 : -2);
        e.Handled = true;
    }

    private void SetupDemo()
    {
        _demoClock = Stopwatch.StartNew();

        var samples = new (string Text, string? Translation)[]
        {
            ("窗外的夜色慢慢安静下来", null),
            ("These are sample lines for the scrolling demo", "这些是滚动歌词的演示文本"),
            ("Feel free to tweak them in the source code", null),
            ("当前这一行会随播放进度逐字高亮", "The current line highlights as playback progresses"),
            ("已唱过的部分显示为高亮颜色", null),
            ("未唱的部分保持基础颜色", null),
            ("相邻行会以较小字号淡出显示", null),
            ("演示内容均为程序自带示例", null),
            ("不包含任何正式歌曲的歌词", null),
            ("感谢使用 Scrolling Lyrics", null),
            ("祝你听歌愉快", null),
        };

        var lines = new List<RenderLine>();
        double t = 2600;
        foreach (var (text, translation) in samples)
        {
            var syllables = new List<RenderSyllable>();
            double st = t;
            var i = 0;
            while (i < text.Length)
            {
                int len;
                if (char.IsWhiteSpace(text[i])) len = 1;
                else if (text[i] < 128)
                {
                    len = 1;
                    while (i + len < text.Length && text[i + len] < 128 && !char.IsWhiteSpace(text[i + len])) len++;
                    if (i + len < text.Length && text[i + len] == ' ') len++;
                }
                else len = Math.Min(2, text.Length - i);

                var segment = text.Substring(i, len);
                var duration = segment.All(char.IsWhiteSpace) ? 90 : 170 + 26.0 * segment.Length;
                syllables.Add(new RenderSyllable { Text = segment, StartMs = (int)st, EndMs = (int)(st + duration) });
                st += duration;
                i += len;
            }
            lines.Add(new RenderLine { Text = text, Translation = translation, StartMs = (int)t, EndMs = (int)st, Syllables = syllables });
            t = st + 1000;
        }

        _demoTotal = lines[^1].EndMs + 6000;
        LyricsView.PositionProvider = () => (_demoClock.Elapsed.TotalMilliseconds + 2500) % _demoTotal;
        LyricsView.HasSessionProvider = () => true;
        LyricsView.SetLines(lines);
        ApplySizeToWindow();
    }
}

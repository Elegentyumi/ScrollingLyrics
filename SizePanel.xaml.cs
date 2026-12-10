using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ScrollingLyrics;

public partial class SizePanel : Window
{
    public event Action<double>? FontSizeLive;
    public event Action<double>? WidthLive;
    public event Action<double>? TiltLive;
    public event Action<double>? InsetLive;
    public event Action<string>? AlignmentLive;
    public event Action? AutoWidthRequested;
    public event Action? InteractionEnded;

    private bool _syncing;

    public SizePanel(double fontSize, double width, double tiltAngle, double insetPercent, string alignment)
    {
        InitializeComponent();
        Sync(fontSize, width, tiltAngle, insetPercent, alignment);

        FontSlider.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            FontValue.Text = $"{e.NewValue:0}";
            FontSizeLive?.Invoke(Math.Round(e.NewValue));
        };
        WidthSlider.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            WidthValue.Text = $"{e.NewValue:0}";
            WidthLive?.Invoke(Math.Round(e.NewValue));
        };
        TiltSlider.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            TiltValue.Text = $"{e.NewValue:+0;-0;0}°";
            TiltLive?.Invoke(Math.Round(e.NewValue));
        };
        InsetSlider.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            InsetValue.Text = $"{e.NewValue:0}%";
            InsetLive?.Invoke(Math.Round(e.NewValue));
        };

        foreach (var slider in new[] { FontSlider, WidthSlider, TiltSlider, InsetSlider })
        {
            slider.PreviewMouseLeftButtonUp += (_, _) => InteractionEnded?.Invoke();
            slider.LostMouseCapture += (_, _) => InteractionEnded?.Invoke();
        }

        AutoWidthButton.Click += (_, _) => AutoWidthRequested?.Invoke();
        AlignLeftButton.Click += (_, _) => SetAlignment("Left");
        AlignCenterButton.Click += (_, _) => SetAlignment("Center");
        AlignRightButton.Click += (_, _) => SetAlignment("Right");
        CloseButton.Click += (_, _) => Close();
        HeaderBar.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void SetAlignment(string alignment)
    {
        UpdateAlignButtons(alignment);
        AlignmentLive?.Invoke(alignment);
    }

    private void UpdateAlignButtons(string alignment)
    {
        var active = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255));
        var idle = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
        AlignLeftButton.Background = alignment == "Left" ? active : idle;
        AlignCenterButton.Background = alignment == "Center" ? active : idle;
        AlignRightButton.Background = alignment == "Right" ? active : idle;
    }

    public void Sync(double fontSize, double width, double tiltAngle, double insetPercent, string alignment)
    {
        _syncing = true;
        FontSlider.Value = Math.Clamp(fontSize, FontSlider.Minimum, FontSlider.Maximum);
        WidthSlider.Value = Math.Clamp(width, WidthSlider.Minimum, WidthSlider.Maximum);
        TiltSlider.Value = Math.Clamp(tiltAngle, TiltSlider.Minimum, TiltSlider.Maximum);
        InsetSlider.Value = Math.Clamp(insetPercent, InsetSlider.Minimum, InsetSlider.Maximum);
        _syncing = false;
        FontValue.Text = $"{fontSize:0}";
        WidthValue.Text = $"{width:0}";
        TiltValue.Text = $"{tiltAngle:+0;-0;0}°";
        InsetValue.Text = $"{insetPercent:0}%";
        InsetSlider.IsEnabled = alignment != "Center";
        UpdateAlignButtons(alignment);
    }

    public void ShowNear(Window owner)
    {
        Opacity = 0;
        Show();

        Left = owner.Left + (owner.Width - ActualWidth) / 2;
        Top = owner.Top - ActualHeight - 12;

        var wa = SystemParameters.WorkArea;
        if (Top < wa.Top + 8)
            Top = owner.Top + owner.Height + 12;
        Left = Math.Clamp(Left, wa.Left + 8, Math.Max(wa.Left + 8, wa.Right - ActualWidth - 8));
        Top = Math.Clamp(Top, wa.Top + 8, Math.Max(wa.Top + 8, wa.Bottom - ActualHeight - 8));

        Opacity = 1;
    }
}

using System.Windows;
using System.Windows.Input;

namespace ScrollingLyrics;

public partial class SizePanel : Window
{
    public event Action<double>? FontSizeLive;
    public event Action<double>? WidthLive;
    public event Action? AutoWidthRequested;
    public event Action? InteractionEnded;

    private bool _syncing;

    public SizePanel(double fontSize, double width)
    {
        InitializeComponent();
        Sync(fontSize, width);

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

        foreach (var slider in new[] { FontSlider, WidthSlider })
        {
            slider.PreviewMouseLeftButtonUp += (_, _) => InteractionEnded?.Invoke();
            slider.LostMouseCapture += (_, _) => InteractionEnded?.Invoke();
        }

        AutoWidthButton.Click += (_, _) => AutoWidthRequested?.Invoke();
        CloseButton.Click += (_, _) => Close();
        HeaderBar.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public void Sync(double fontSize, double width)
    {
        _syncing = true;
        FontSlider.Value = Math.Clamp(fontSize, FontSlider.Minimum, FontSlider.Maximum);
        WidthSlider.Value = Math.Clamp(width, WidthSlider.Minimum, WidthSlider.Maximum);
        _syncing = false;
        FontValue.Text = $"{fontSize:0}";
        WidthValue.Text = $"{width:0}";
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

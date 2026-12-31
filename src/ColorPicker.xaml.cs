using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SnipPro;

/// <summary>Any color, from a field of shades, a bar of hues or its code.</summary>
sealed partial class ColorPicker : Window
{
    /// <summary>The colors chosen since the start, the latest first.</summary>
    static readonly List<Color> recent = [];

    /// <summary>From 0 to 1. The hue is in its bar, so that it is still known while the color is gray.</summary>
    double saturation, brightness;
    bool syncing;

    public Color Color { get; private set; }

    public static Color? Ask(Window owner, Color current)
    {
        var dialog = new ColorPicker(current);
        if (Message.Open(dialog, owner) != true) return null;
        recent.Remove(dialog.Color);
        recent.Insert(0, dialog.Color);
        if (recent.Count > 10) recent.RemoveAt(10);
        return dialog.Color;
    }

    public ColorPicker(Color current)
    {
        InitializeComponent();
        foreach (var color in recent)
        {
            var button = new Button
            {
                Style = (Style)FindResource("IconButton"), Width = double.NaN, Height = 28, Margin = new Thickness(0), ToolTip = Ltr(Hex(color)),
                Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(color), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray },
            };
            button.Click += (_, _) => Pick(color);
            Recent.Children.Add(button);
        }
        Shades.SizeChanged += (_, _) => Mark();
        Pick(Color.FromRgb(current.R, current.G, current.B));
        Loaded += (_, _) => { CodeBox.Focus(); CodeBox.SelectAll(); };
    }

    readonly PointerHint preview = new();
    bool sampling;

    void Screen_Click(object sender, RoutedEventArgs e)
    {
        if (!CaptureMouse()) return;
        sampling = true;
        Mouse.OverrideCursor = Cursors.Cross;
        PreviewSample();
    }

    void PreviewSample()
    {
        if (Native.ScreenColor() is Color sample)
            preview.Show(this, Mouse.GetPosition(this), Hex(sample), sample);
        else preview.Hide();
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (sampling) PreviewSample();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (!sampling) return;
        e.Handled = true;
        var sample = e.ChangedButton == MouseButton.Left ? Native.ScreenColor() : null;
        ReleaseMouseCapture();
        if (sample is Color color) Pick(color);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!sampling) return;
        e.Handled = true;
        if (e.Key == Key.Escape) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!sampling) return;
        sampling = false;
        Mouse.OverrideCursor = null;
        preview.Hide();
    }

    internal static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>A code such as "#1A2B3C", also without the sign, or null.</summary>
    internal static Color? Read(string code)
    {
        code = code.Trim().TrimStart('#');
        return code.Length == 6 && int.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;
    }

    internal static (double Hue, double Saturation, double Brightness) Split(Color c)
    {
        double most = Math.Max(c.R, Math.Max(c.G, c.B)), range = most - Math.Min(c.R, Math.Min(c.G, c.B));
        double hue = range == 0 ? 0 : most == c.R ? (c.G - c.B) / range : most == c.G ? 2 + (c.B - c.R) / range : 4 + (c.R - c.G) / range;
        return ((hue * 60 + 360) % 360, most == 0 ? 0 : range / most, most / 255);
    }

    internal static Color Mix(double hue, double saturation, double brightness)
    {
        byte Part(int shift)
        {
            double k = (shift + hue / 60) % 6;
            return (byte)Math.Round(255 * brightness * (1 - saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return Color.FromRgb(Part(5), Part(3), Part(1));
    }

    /// <summary>Shows a color that was given as a whole.</summary>
    void Pick(Color color, bool typed = false)
    {
        (double hue, saturation, brightness) = Split(color);
        syncing = true;
        // Gray has no hue of its own.
        if (saturation > 0) HueBar.Value = hue;
        syncing = false;
        Show(color, typed);
    }

    void Show(Color color, bool typed = false)
    {
        Color = color;
        Chip.Background = new SolidColorBrush(color);
        Pure.Background = new SolidColorBrush(Mix(HueBar.Value, 1, 1));
        Mark();
        OkButton.IsEnabled = true;
        // Not while it is typed, because the cursor would jump.
        if (typed) return;
        syncing = true;
        CodeBox.Text = Hex(color);
        syncing = false;
    }

    /// <summary>Puts the ring where the color is.</summary>
    void Mark()
    {
        Canvas.SetLeft(Spot, saturation * Shades.ActualWidth);
        Canvas.SetTop(Spot, (1 - brightness) * Shades.ActualHeight);
    }

    void Shade(double strong, double bright)
    {
        (saturation, brightness) = (Math.Clamp(strong, 0, 1), Math.Clamp(bright, 0, 1));
        Show(Mix(HueBar.Value, saturation, brightness));
    }

    void Hue_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!syncing && IsInitialized) Shade(saturation, brightness);
    }

    void Code_Changed(object sender, TextChangedEventArgs e)
    {
        if (syncing || !IsInitialized) return;
        if (Read(CodeBox.Text) is { } color) Pick(color, typed: true); else OkButton.IsEnabled = false;
    }

    // ---- Mouse and keys, for the field and the bar -------------------------------------------------------------

    void Area_Pressed(object sender, MouseButtonEventArgs e)
    {
        var area = (FrameworkElement)sender;
        area.Focus();
        area.CaptureMouse();
        Follow(area, e.GetPosition(area));
        e.Handled = true;
    }

    void Area_Moved(object sender, MouseEventArgs e)
    {
        var area = (FrameworkElement)sender;
        if (area.IsMouseCaptured) Follow(area, e.GetPosition(area));
    }

    void Area_Released(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    internal void Follow(FrameworkElement area, Point at)
    {
        // The middle of the ring on the bar can't get to the very ends.
        double edge = area == HueBar ? 8 : 0, x = (at.X - edge) / (area.ActualWidth - 2 * edge);
        if (area == HueBar) HueBar.Value = 360 * Math.Clamp(x, 0, 1); else Shade(x, 1 - at.Y / area.ActualHeight);
    }

    void Shades_KeyDown(object sender, KeyEventArgs e)
    {
        const double step = 0.01;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Left: Shade(saturation - step, brightness); break;
            case Key.Right: Shade(saturation + step, brightness); break;
            case Key.Up: Shade(saturation, brightness + step); break;
            case Key.Down: Shade(saturation, brightness - step); break;
            default: e.Handled = false; break;
        }
    }

    void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}

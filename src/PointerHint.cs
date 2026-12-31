using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SnipPro;

sealed class PointerHint
{
    readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 14, FlowDirection = FlowDirection.LeftToRight };
    readonly Popup popup = new() { Placement = PlacementMode.RelativePoint, AllowsTransparency = true, IsHitTestVisible = false };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(950) };

    public PointerHint()
    {
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 4, 11, 4), Child = label
        };
        timer.Tick += (_, _) => Hide();
    }

    public void Show(UIElement target, Point at, string text, Color? sample = null, double radius = 0)
    {
        timer.Stop();
        label.Text = text;
        ((Border)popup.Child).BorderBrush = sample is Color c ? new SolidColorBrush(c) : Brushes.White;
        popup.PlacementTarget = target;
        popup.HorizontalOffset = at.X + 18 + radius;
        popup.VerticalOffset = at.Y + 20 + radius;
        popup.IsOpen = true;
        if (sample == null) timer.Start();
    }

    public void Hide()
    {
        timer.Stop();
        popup.IsOpen = false;
    }
}

/// <summary>Separate from the artwork, so moving the cursor never repaints or exports the picture.</summary>
sealed class BrushPreview : FrameworkElement
{
    readonly PointerHint hint = new();
    static readonly Pen Outer = new(Brushes.Black, 2.5);
    static readonly Pen Inner = new(Brushes.White, 1);
    Point center;
    double radius;

    public BrushPreview()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void Track(FrameworkElement target, Func<double> diameter)
    {
        target.MouseMove += (_, e) =>
        {
            hint.Hide();
            double width = target.Cursor == Cursors.Cross ? diameter() : 0;
            Set(e.GetPosition(this), width);
        };
        target.MouseLeave += (_, _) => Clear();
        target.MouseDown += (_, _) => hint.Hide();
        target.Unloaded += (_, _) => Clear();
        target.AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, e) =>
        {
            if (radius <= 0 || target.Cursor != Cursors.Cross) return;
            e.Cursor = Cursors.None;
            e.Handled = true;
        }), handledEventsToo: true);
    }

    public void Clear()
    {
        hint.Hide();
        Set(default, 0);
    }

    public void ShowSize(Point at, double pixels, double diameter)
    {
        Set(at, diameter);
        hint.Show(this, at, $"{pixels:0} px", radius: radius);
    }

    internal void Set(Point at, double diameter)
    {
        if (radius == 0 && diameter == 0) return;
        bool changed = (radius > 0) != (diameter > 0);
        center = at;
        radius = diameter / 2;
        InvalidateVisual();
        if (changed && IsLoaded) Mouse.UpdateCursor();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (radius <= 0) return;
        dc.DrawEllipse(null, Outer, center, radius, radius);
        dc.DrawEllipse(null, Inner, center, radius, radius);
        if (radius >= 4) dc.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), center, 1, 1);
    }
}

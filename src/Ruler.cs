using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace SnipPro;

/// <summary>A ruler along the top or left of the view, in picture pixels. Dragging out of it pulls a guide.</summary>
sealed class Ruler : FrameworkElement
{
    static readonly DependencyProperty InkProperty = TextElement.ForegroundProperty.AddOwner(typeof(Ruler), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Where the picture starts, how large one of its pixels is, and where the pointer is.</summary>
    (double Origin, double Scale, double? Pointer) shown = (0, 1, null);

    public bool Vertical { get; set; }
    public CanvasView? Paper { get; set; }

    public Ruler()
    {
        ClipToBounds = true;
        SetResourceReference(InkProperty, "TextFillColorSecondaryBrush");
    }

    public void Show(double origin, double scale, double? pointer)
    {
        if (shown == (origin, scale, pointer)) return;
        shown = (origin, scale, pointer);
        InvalidateVisual();
    }

    /// <summary>Picture pixels between two numbers: 1, 2 or 5 times a power of ten, with room for the text.</summary>
    public static double Step(double scale)
    {
        double power = 1;
        while (true)
        {
            foreach (int digit in new[] { 1, 2, 5 }) if (digit * power * scale >= 60) return digit * power;
            power *= 10;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (origin, scale, pointer) = shown;
        double length = Vertical ? ActualHeight : ActualWidth, depth = Vertical ? ActualWidth : ActualHeight;
        // Painted, though invisibly, so that the mouse finds it everywhere.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        // From here on everything is drawn as if the ruler lay flat.
        if (Vertical) dc.PushTransform(new MatrixTransform(0, 1, 1, 0, 0, 0));
        var ink = (Brush)GetValue(InkProperty);
        var pen = new Pen(ink, 1);
        void Tick(double x, double size) => dc.DrawLine(pen, new Point(Math.Round(x) + .5, depth - size), new Point(Math.Round(x) + .5, depth));

        double step = Step(scale);
        int parts = new[] { 10, 5, 4, 2, 1 }.First(n => n == 1 || step % n == 0 && step / n * scale >= 5);
        for (double at = Math.Floor(-origin / scale / step) * step; origin + at * scale < length; at += step)
        {
            double x = origin + at * scale;
            Tick(x, depth);
            for (int i = 1; i < parts; i++) Tick(x + step / parts * i * scale, i * 2 == parts ? 7 : 4);
            var text = new FormattedText(((long)at).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, ink, 1);
            // The flat drawing is mirrored over the diagonal on the left ruler, so its numbers are turned to read upwards.
            if (Vertical) dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, 2 * x + 6 + text.Width, 0));
            dc.DrawText(text, new Point(x + 3, -1));
            if (Vertical) dc.Pop();
        }
        if (pointer is { } p) dc.DrawLine(new Pen(Brushes.OrangeRed, 1), new Point(Math.Round(origin + p * scale) + .5, 0), new Point(Math.Round(origin + p * scale) + .5, depth));
        if (Vertical) dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Paper == null) return;
        e.Handled = true;
        Paper.PullGuide(Vertical);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Paper?.MoveTo(e.GetPosition(Paper), free: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Paper?.Release();
    }
}

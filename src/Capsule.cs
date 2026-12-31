using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace SnipPro;

/// <summary>
/// An upright bar that folds into a circle like the icon of SnipPro. It is always on top, and Windows leaves it out of snips and recordings.
/// It folds by itself when the user goes on in another program, unless it is pinned: then it stays open and where it is.
/// </summary>
abstract class Capsule : Window
{
    Border shell = null!;
    Button head = null!;
    StackPanel controls = null!;
    ToggleButton pin = null!;
    /// <summary>Only the circle shows.</summary>
    bool folded;
    /// <summary>The controls are above the circle and not below it.</summary>
    bool up;
    readonly DispatcherTimer away = new();

    // A tooltip is a window of its own, so it has to be kept out of pictures and recordings too.
    static Capsule() => EventManager.RegisterClassHandler(typeof(ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, new RoutedEventHandler((sender, _) =>
    {
        var tip = (ToolTip)sender;
        if (tip.PlacementTarget is { } owner && GetWindow(owner) is Capsule && PresentationSource.FromVisual(tip) is HwndSource source)
            Native.SetWindowDisplayAffinity(source.Handle, Native.ExcludeFromCapture);
    }));

    protected Capsule()
    {
        Title = "SnipPro";
        ThemeMode = ThemeMode.Dark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Topmost = true;
        // It keeps its size when the controls fold away, so the circle never moves. Clicks go through where nothing is drawn.
        SizeToContent = SizeToContent.WidthAndHeight;
    }

    internal bool Pinned => pin.IsChecked == true;
    internal bool Folded => folded;
    /// <summary>It must not fold by itself now.</summary>
    protected virtual bool Needed => false;
    /// <summary>What the circle tells while it is all that shows.</summary>
    protected abstract string Summary { get; }

    /// <param name="setting">Where the pin is remembered.</param>
    protected void Assemble(Border shell, Button head, StackPanel controls, ToggleButton pin, string setting)
    {
        (this.shell, this.head, this.controls, this.pin) = (shell, head, controls, pin);
        pin.IsChecked = Registry.GetValue(Lang.SettingsKey, setting, null) is 1;
        pin.Click += (_, _) => { Registry.SetValue(Lang.SettingsKey, setting, Pinned ? 1 : 0); Relax(); };
        // The mouse is looked after by Track, which has to tell a click from a drag. This is for the keyboard and screen readers.
        head.Click += (_, _) => Fold(!folded);
        head.ToolTipOpening += (_, _) => head.ToolTip = folded ? Summary : T("Collapse");
        FloatingTools.Track(this, head, () => Fold(!folded), Settle, () => Pinned);
        head.Cursor = Cursors.Hand;
        away.Tick += (_, _) =>
        {
            away.Stop();
            if (IsVisible && !folded && !Pinned && !Needed && !IsActive && !IsMouseOver) Fold(true);
        };
        Deactivated += (_, _) => Relax();
        MouseLeave += (_, _) => Relax();
        IsVisibleChanged += (_, _) => Relax();
        Closed += (_, _) => away.Stop();
    }

    /// <summary>Looks in a moment whether it can get out of the way, like a card nobody points at.</summary>
    protected void Relax()
    {
        away.Stop();
        away.Interval = TimeSpan.FromMilliseconds(Motion.Rest);
        away.Start();
    }

    /// <summary>How many pixels it takes on a monitor.</summary>
    protected Size SizeAt(double scale) => new(Math.Round(((FrameworkElement)Content).ActualWidth * scale), Math.Round(((FrameworkElement)Content).ActualHeight * scale));

    /// <summary>Puts it on the screen for the first time, once it is loaded.</summary>
    protected void PlaceAt(Point at, double scale)
    {
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Native.AllowNarrow);
        var size = SizeAt(scale);
        Native.Place(this, new Int32Rect((int)at.X, (int)at.Y, (int)size.Width, (int)size.Height));
        // It was measured with the least width of Windows, and the circle has to be as wide as the window.
        InvalidateMeasure();
        UpdateLayout();
        Settle();
    }

    /// <summary>Folds the controls into the circle, or unfolds them.</summary>
    internal void Fold(bool on)
    {
        if (folded == on) return;
        folded = on;
        if (!on) controls.Visibility = Visibility.Visible;
        shell.VerticalAlignment = up ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        // Hidden and not collapsed, because of the size.
        Motion.Run(controls, OpacityProperty, on ? 0 : 1, on ? Motion.Tools : Motion.Appear, done: () => { if (folded) controls.Visibility = Visibility.Hidden; });
        Motion.Run(shell, HeightProperty, on ? head.Height : ((FrameworkElement)shell.Parent).ActualHeight, on ? Motion.Leave : Motion.Appear, Motion.Quick, from: shell.ActualHeight);
        Relax();
    }

    /// <summary>Where the circle is.</summary>
    protected Int32Rect Circle
    {
        get
        {
            var box = Native.Bounds(this);
            return new(box.X, up ? box.Y + box.Height - box.Width : box.Y, box.Width, box.Width);
        }
    }

    /// <summary>Keeps in view what shows of the window, and lets the controls unfold to the side of the circle that has room for them.</summary>
    internal void Settle()
    {
        if (!IsVisible) return;
        var (box, circle) = (Native.Bounds(this), Circle);
        var work = Forms.Screen.FromPoint(new Gdi.Point(circle.X + circle.Width / 2, circle.Y + circle.Width / 2)).WorkingArea;
        var (to, above) = Fit(box, up, folded, new Int32Rect(work.X, work.Y, work.Width, work.Height));
        Turn(above);
        if (folded) shell.VerticalAlignment = up ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        if (to != box) Native.Place(this, to);
    }

    /// <summary>Puts the controls above the circle or below it. The order goes round with them, so that the first one is always next to it.</summary>
    internal void Turn(bool above)
    {
        if (up == above) return;
        up = above;
        DockPanel.SetDock(head, up ? Dock.Bottom : Dock.Top);
        var parts = controls.Children.Cast<FrameworkElement>().Reverse().ToList();
        controls.Children.Clear();
        foreach (var part in parts) controls.Children.Add(part);
        foreach (var part in parts.Append(controls)) part.Margin = new Thickness(part.Margin.Left, part.Margin.Bottom, part.Margin.Right, part.Margin.Top);
    }

    /// <summary>Where the window has to be. The circle is as high as the window is wide, and moves only if it is out of view itself.</summary>
    /// <param name="up">The controls are above the circle.</param>
    internal static (Int32Rect Box, bool Up) Fit(Int32Rect box, bool up, bool folded, Int32Rect work)
    {
        int head = box.Width, rest = box.Height - head, bottom = work.Y + work.Height;
        int x = Math.Clamp(box.X, work.X, Math.Max(work.X, work.X + work.Width - box.Width));
        if (!folded) return (box with { X = x, Y = Math.Clamp(box.Y, work.Y, Math.Max(work.Y, bottom - box.Height)) }, up);
        int circle = Math.Clamp(up ? box.Y + rest : box.Y, work.Y, Math.Max(work.Y, bottom - head));
        up = up ? circle - rest >= work.Y : circle + box.Height > bottom;
        return (box with { X = x, Y = up ? circle - rest : circle }, up);
    }
}

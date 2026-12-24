using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>
/// A snip that stays on top of all other windows, to look at while working. At 100% each of its pixels is one of the screen's.
/// Snips and recordings show it, because the user has put it there to be seen.
/// </summary>
sealed class PinWindow : FloatingWindow
{
    /// <summary>Room for the shadow around the picture, and how round its corners are.</summary>
    const double Shade = 20, Corner = 8;
    /// <summary>The buttons would cover a picture smaller than this. It still has its menu and keys.</summary>
    const double LeastWide = 110, LeastHigh = 84;
    /// <summary>How far the edges that change the size reach outwards and inwards, how much of them belongs to a corner, and the size of a button.</summary>
    const double Outside = 6, Inside = 7, Angle = 20, Knob = 42;

    readonly BitmapSource image;
    readonly Task<byte[]> png;
    readonly Grid body = new() { Margin = new Thickness(Shade), Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), RenderTransformOrigin = new Point(0.5, 0.5) };
    readonly Grid picture = new() { Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.45 } };
    readonly Grid tools = new() { Opacity = 0, IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.5 } };
    readonly ScaleTransform size = new();
    // Nearly see-through: Windows lets clicks through where nothing at all is drawn.
    readonly Border edge = new() { Margin = new Thickness(-Outside), BorderThickness = new Thickness(Outside + Inside), BorderBrush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    readonly ToolTip note = new();
    readonly DispatcherTimer quiet = new() { Interval = TimeSpan.FromMilliseconds(Motion.Message) };
    /// <summary>The unlock button of a locked pin. It has a window of its own, because clicks go through the pin.</summary>
    Window? unlock;
    /// <summary>The edge being pulled, with how it began.</summary>
    (Rect Spot, double Zoom, Vector Side, Point From)? pull;
    double seen = 1;
    bool dragging, leaving;

    /// <summary>The snip with everything drawn on it still editable.</summary>
    public PaintDocument Picture { get; }
    /// <summary>Clicks go through to what lies below.</summary>
    internal bool Locked { get; private set; }
    /// <summary>The picture without its shadow, in screen pixels.</summary>
    internal Rect Spot { get; private set; }
    internal double Zoom => Spot.Width / image.PixelWidth;

    /// <param name="place">Where the snip was taken. It appears right there, unless it would cover most of the screen.</param>
    /// <param name="others">Pins there are already, so that a new one does not hide the last.</param>
    public PinWindow(PaintDocument picture, Int32Rect? place = null, int others = 0)
    {
        (Picture, image) = (picture, picture.Flatten());
        png = Task.Run(() => ImageActions.Png(image));
        UseLayoutRounding = true;

        var at = place is { } known ? new System.Drawing.Point(known.X + known.Width / 2, known.Y + known.Height / 2) : Forms.Cursor.Position;
        var work = Forms.Screen.FromPoint(at).WorkingArea;
        Spot = First(image.PixelWidth, image.PixelHeight, new Rect(work.X, work.Y, work.Width, work.Height), others);
        if (place is { } spot && Zoom == 1 && (spot.Width, spot.Height) == (image.PixelWidth, image.PixelHeight)) Spot = new Rect(spot.X, spot.Y, spot.Width, spot.Height);

        // A picture is never mirrored, whatever the language, but the buttons change sides.
        var view = new Image { Source = image, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        view.SizeChanged += (_, e) => view.Clip = new RectangleGeometry(new Rect(e.NewSize), Corner, Corner);
        this.picture.Children.Add(view);
        tools.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(Lang.Flow)) { Source = Lang.Current });
        tools.Children.Add(SnipCard.Round("\uE711", "Close", HorizontalAlignment.Left, VerticalAlignment.Top, Leave));
        tools.Children.Add(SnipCard.Round("\uE72E", "Lock, so that clicks go through", HorizontalAlignment.Right, VerticalAlignment.Top, () => Lock(true)));
        tools.Children.Add(SnipCard.Round("\uE70F", "Open in editor", HorizontalAlignment.Left, VerticalAlignment.Bottom, Edit));
        // Drawn and not a letter, so that it points out of the picture on both sides.
        var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,1 V11 M4,6 H13 M9.5,2.5 L13,6 L9.5,9.5"), Stroke = Brushes.Black, StrokeThickness = 1.2 };
        var grip = SnipCard.Round(arrow, "Drag into another program", HorizontalAlignment.Right, VerticalAlignment.Bottom, () => { });
        grip.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; DragOut(); };
        tools.Children.Add(grip);
        body.RenderTransform = size;
        body.Children.Add(this.picture);
        body.Children.Add(tools);
        body.Children.Add(edge);
        body.SetBinding(ToolTipProperty, Bind("The wheel changes the size, {0}+wheel fades it. Double-click edits, the middle button closes.", "Ctrl"));
        ToolTipService.SetInitialShowDelay(body, 900);
        ToolTipService.SetPlacement(body, PlacementMode.Bottom);
        Content = body;
        ContextMenu = SnipCard.MakeMenu(
            ("Copy", "Ctrl+C", Copy), ("Save", "Ctrl+S", Save), ("Open in editor", "Ctrl+E", Edit), ("Get text from picture", "Ctrl+T", ReadText), ("Share", "", Share),
            null,
            ("Actual size", "0", () => ZoomTo(1)), ("Lock, so that clicks go through", "", () => Lock(true)),
            null,
            ("Close", "Del", Leave));

        note.PlacementTarget = body;
        note.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(Lang.Flow)) { Source = Lang.Current });
        quiet.Tick += (_, _) => { quiet.Stop(); note.IsOpen = false; };
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Native.AllowAnySize);
        };
        // On a monitor with another scaling, WPF keeps the size in its own units and not in pixels.
        DpiChanged += (_, _) => { if (dragging) Follow(); Put(); };
        edge.MouseMove += (_, e) => Pull(e.GetPosition(edge));
        edge.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            pull = (Spot, Zoom, SideAt(e.GetPosition(edge)), Pointer);
            edge.CaptureMouse();
            Refresh();
        };
        edge.MouseLeftButtonUp += (_, _) => edge.ReleaseMouseCapture();
        edge.LostMouseCapture += (_, _) => { pull = null; Refresh(); };
        body.MouseEnter += (_, _) => Refresh();
        body.MouseLeave += (_, _) => Refresh();
        body.SizeChanged += (_, _) => Refresh();
        KeyDown += (_, e) => e.Handled = Press(e.Key, Keyboard.Modifiers);
        MouseWheel += (_, e) =>
        {
            double notches = (double)e.Delta / Mouse.MouseWheelDeltaForOneLine;
            // The wheel also comes while another program has the keyboard.
            if (Native.CtrlHeld) Fade(seen + 0.1 * notches);
            else ZoomTo(Zoom * Math.Pow(1.1, notches), Pointer);
        };
        MouseDown += Mouse_Down;
        // Out of the way for a while, such as during a scroll capture.
        IsVisibleChanged += (_, _) => { if (unlock != null) unlock.Visibility = Visibility; };
        Closed += (_, _) => { quiet.Stop(); note.IsOpen = false; };
    }

    /// <summary>Shows the pin without taking the focus from the program the user works in.</summary>
    public void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Put();
        // Coming to a monitor with another scaling, the window was resized once more by that.
        Put();
        Show();
        Motion.Run(body, OpacityProperty, 1, Motion.Appear, from: 0);
    }

    // ---- Place and size ----------------------------------------------------------------------------------------

    /// <summary>In the middle of the screen, and small enough to leave some of it free.</summary>
    internal static Rect First(int width, int height, Rect work, int others)
    {
        double zoom = Math.Min(1, Math.Min(work.Width * 0.8 / width, work.Height * 0.8 / height)), step = 24 * (others % 5);
        var size = new Size(width * zoom, height * zoom);
        return new Rect(new Point(Math.Round(work.X + (work.Width - size.Width) / 2 + step), Math.Round(work.Y + (work.Height - size.Height) / 2 + step)), size);
    }

    /// <summary>Keeps a pin large enough to be found again, and small enough for Windows to draw it smoothly.</summary>
    internal static double Limit(double zoom, int width, int height)
    {
        const double pixels = 16e6, side = 30000;
        double most = Math.Min(Math.Min(5, side / Math.Max(width, height)), Math.Sqrt(pixels / ((double)width * height)));
        return Math.Clamp(zoom, Math.Min(most, Math.Clamp(24.0 / Math.Min(width, height), 0.05, 1)), most);
    }

    /// <summary>Changes the size and leaves one point where it is.</summary>
    internal static Rect Around(Rect spot, double times, Point at) =>
        new(at + (spot.TopLeft - at) * times, new Size(spot.Width * times, spot.Height * times));

    /// <param name="at">The screen point that stays in place, or null for the middle.</param>
    internal void ZoomTo(double wanted, Point? at = null)
    {
        double now = Zoom, next = Limit(wanted, image.PixelWidth, image.PixelHeight);
        // It stops at the real size on the way, where the picture is sharp.
        if ((now - 1) * (next - 1) < 0) next = 1;
        // The size comes from the picture again, or rounding would add up and never quite reach 100%.
        Spot = new Rect(Around(Spot, next / now, at ?? Spot.TopLeft + (Vector)Spot.Size / 2).TopLeft, new Size(image.PixelWidth * next, image.PixelHeight * next));
        Put();
        Say(Percent(next));
    }

    static Point Pointer => new(Forms.Cursor.Position.X, Forms.Cursor.Position.Y);

    /// <summary>Which edge or corner a point on the border belongs to: -1, 0 or 1 to the right and down.</summary>
    internal Vector SideAt(Point p)
    {
        static int Of(double at, double length) => at < Angle ? -1 : at > length - Angle ? 1 : 0;
        return new Vector(Of(p.X, edge.ActualWidth), Of(p.Y, edge.ActualHeight));
    }

    /// <summary>How many times larger a pin gets when an edge is pulled, and what stays in place: the middle of the other side, or the other corner.</summary>
    internal static (double Times, Point Stays) Pulled(Rect spot, Vector side, Point from, Point to)
    {
        var stays = new Point(spot.X + spot.Width * (1 - side.X) / 2, spot.Y + spot.Height * (1 - side.Y) / 2);
        // A side only follows the mouse straight away from it.
        Vector Along(Point p) => new((p.X - stays.X) * Math.Abs(side.X), (p.Y - stays.Y) * Math.Abs(side.Y));
        return (Along(from) * Along(to) / Along(from).LengthSquared, stays);
    }

    void Pull(Point at)
    {
        if (pull is { } began)
        {
            var (times, stays) = Pulled(began.Spot, began.Side, began.From, Pointer);
            ZoomTo(began.Zoom * times, stays);
            return;
        }
        var side = SideAt(at);
        edge.Cursor = side.X == 0 ? Cursors.SizeNS : side.Y == 0 ? Cursors.SizeWE : side.X == side.Y ? Cursors.SizeNWSE : Cursors.SizeNESW;
    }

    void Fade(double wanted)
    {
        seen = Math.Clamp(Math.Round(wanted, 2), 0.2, 1);
        Motion.Run(picture, OpacityProperty, seen, Motion.Leave, Motion.Quick);
        Say($"{T("Opacity")} {Percent(seen)}");
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    void Put()
    {
        int shade = (int)Math.Round(Shade * Scale);
        Native.Place(this, new Int32Rect((int)Math.Round(Spot.X) - shade, (int)Math.Round(Spot.Y) - shade, (int)Math.Round(Spot.Width) + 2 * shade, (int)Math.Round(Spot.Height) + 2 * shade));
        if (unlock == null) return;
        // Where the lock button was, or beside a picture that is too small for it.
        int key = (int)Math.Round(Knob * Scale);
        bool right = !Lang.Current.RightToLeft;
        double inside = HasRoom ? key : 0, x = right ? Spot.Right - inside : Spot.Left - key + inside;
        Native.Place(unlock, new Int32Rect((int)Math.Round(x), (int)Math.Round(Spot.Y), key, key));
    }

    bool HasRoom => Spot.Width / Scale >= LeastWide && Spot.Height / Scale >= LeastHigh;

    /// <summary>Takes note of where the mouse has moved the window.</summary>
    void Follow()
    {
        var now = Native.Bounds(this);
        int shade = (int)Math.Round(Shade * Scale);
        Spot = new Rect(new Point(now.X + shade, now.Y + shade), Spot.Size);
    }

    // ---- Mouse and keys ----------------------------------------------------------------------------------------

    void Mouse_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) Leave();
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { Edit(); return; }
        dragging = true;
        Refresh();
        try { DragMove(); }
        finally { dragging = false; }
        Follow();
        // The scaling may have changed at the very end.
        Put();
        Refresh();
    }

    /// <summary>False when the key means nothing here.</summary>
    internal bool Press(Key key, ModifierKeys held)
    {
        if (Locked || leaving) return false;
        int step = held == ModifierKeys.Shift ? 10 : 1;
        Action? action = (held, key) switch
        {
            (ModifierKeys.None or ModifierKeys.Shift, Key.Left) => () => Move(-step, 0),
            (ModifierKeys.None or ModifierKeys.Shift, Key.Right) => () => Move(step, 0),
            (ModifierKeys.None or ModifierKeys.Shift, Key.Up) => () => Move(0, -step),
            (ModifierKeys.None or ModifierKeys.Shift, Key.Down) => () => Move(0, step),
            (_, Key.OemPlus or Key.Add) => () => ZoomTo(Zoom * 1.1),
            (_, Key.OemMinus or Key.Subtract) => () => ZoomTo(Zoom / 1.1),
            (ModifierKeys.None, Key.D0 or Key.NumPad0) => () => ZoomTo(1),
            (ModifierKeys.Control, Key.C) => Copy,
            (ModifierKeys.Control, Key.S) => Save,
            (ModifierKeys.Control, Key.E) or (ModifierKeys.None, Key.Enter) => Edit,
            (ModifierKeys.Control, Key.T) => ReadText,
            (ModifierKeys.None, Key.Delete) => Leave,
            _ => null,
        };
        action?.Invoke();
        return action != null;
    }

    void Move(int x, int y)
    {
        Spot = Rect.Offset(Spot, x, y);
        Put();
    }

    // ---- Look --------------------------------------------------------------------------------------------------

    void Refresh()
    {
        bool near = body.IsMouseOver && HasRoom && !dragging && pull == null && !Locked && !leaving;
        Motion.Run(tools, OpacityProperty, near ? 1 : 0, near ? Motion.Tools : Motion.Leave, Motion.Quick);
        tools.IsHitTestVisible = near;
    }

    /// <summary>Tells something beside the pointer for a moment, because the picture may be too small to write on.</summary>
    void Say(string text)
    {
        note.Content = text;
        note.Placement = body.IsMouseOver && pull == null ? PlacementMode.Mouse : PlacementMode.Center;
        note.IsOpen = IsVisible;
        // An open one only looks for its place again when this changes.
        note.HorizontalOffset = note.HorizontalOffset == 0 ? 0.01 : 0;
        quiet.Stop();
        quiet.Start();
    }

    /// <summary>Lets clicks through to what lies below, or ends that. A locked pin shows a button to unlock it.</summary>
    internal void Lock(bool on)
    {
        if (Locked == on) return;
        Locked = on;
        Native.MakeClickThrough(this, on);
        Refresh();
        unlock?.Close();
        // Only a window that is shown can own another.
        if (!on || !IsVisible) return;
        var button = SnipCard.Round("\uE785", "Unlock", HorizontalAlignment.Center, VerticalAlignment.Center, () => Lock(false));
        button.Opacity = 0.8;
        button.MouseEnter += (_, _) => button.Opacity = 1;
        button.MouseLeave += (_, _) => button.Opacity = 0.8;
        unlock = new FloatingWindow { Owner = this, Content = button };
        // Closing the pin closes it too, whoever does that.
        unlock.Closed += (_, _) => unlock = null;
        // Snips show the picture without it.
        Native.SetWindowDisplayAffinity(new WindowInteropHelper(unlock).EnsureHandle(), Native.ExcludeFromCapture);
        Put();
        unlock.Show();
    }

    /// <summary>Shrinks, fades and closes.</summary>
    internal void Leave()
    {
        if (leaving) return;
        leaving = true;
        unlock?.Close();
        Native.MakeClickThrough(this);
        Refresh();
        foreach (var side in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Motion.Run(size, side, 0.67, Motion.Leave, Motion.Away);
        Motion.Run(body, OpacityProperty, 0, Motion.Leave, Motion.Away, done: Close);
    }

    // ---- Actions -----------------------------------------------------------------------------------------------

    void Copy()
    {
        if (ImageActions.Copy(image)) Say(T("Copied the picture"));
    }

    void Save()
    {
        if (ImageActions.SaveAs(Picture, this) != null) Say(T("Saved"));
    }

    /// <summary>The editor takes over. A pin that stayed would lie on top of it.</summary>
    void Edit()
    {
        App.Current.OpenEditor(new PaintDocument(Picture.Width, Picture.Height, Picture.Layers));
        Leave();
    }

    async void ReadText() => await ImageActions.ShowText(image, this);

    async void Share()
    {
        // Windows only shows its share window for the one in front.
        Activate();
        await ImageActions.Share(image, this);
    }

    void DragOut() => DragPicture.Carry(this, image, new DataObject(DataFormats.FileDrop, new[] { ImageActions.TempFile(png.Result) }), out _);
}

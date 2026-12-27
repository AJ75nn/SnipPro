using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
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

/// <summary>A window without a frame that stays on top of all others, see-through where nothing is drawn. It comes up without taking the focus.</summary>
class FloatingWindow : Window
{
    public FloatingWindow()
    {
        Title = "SnipPro";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SourceInitialized += (_, _) => Native.HideFromSwitcher(new WindowInteropHelper(this).Handle);
    }
}

/// <summary>
/// The cards in the corner of the screen, one for each finished snip, the newest on top. The snip is already copied or saved then,
/// so a card can go at any time without a loss. The window is see-through, and clicking it leaves the focus with the program the user works in.
/// </summary>
sealed class CardWindow : FloatingWindow
{
    /// <summary>Space to the edges of the screen, between cards, and beside them for the shadow.</summary>
    const double Edge = 24, Gap = 11, Shade = 40, Whole = Edge + SnipCard.Wide + Shade;

    readonly StackPanel stack = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Edge, 0, 0, Edge - Gap) };
    readonly TranslateTransform shift = new();
    readonly Button tab;
    bool hidden;
    int wheel;

    public CardWindow()
    {
        Width = Whole;
        stack.RenderTransform = shift;
        tab = new Button { Style = (Style)Application.Current.FindResource("CardTab"), Content = "\uE70E", Width = SnipCard.Wide, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Edge, 0, 0, 0), Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform() };
        tab.SetBinding(ToolTipProperty, Bind("Show the cards"));
        tab.Click += (_, _) => ShowAgain();
        tab.MouseWheel += (_, e) => { if (e.Delta > 0) ShowAgain(); };
        stack.MouseWheel += (_, e) =>
        {
            // Touchpads send many small steps.
            wheel = e.Delta < 0 ? wheel + e.Delta : 0;
            if (wheel <= -Mouse.MouseWheelDeltaForOneLine / 2) HideCards();
        };
        stack.MouseLeave += (_, _) => wheel = 0;
        var all = new Grid { Children = { stack, tab } };
        // The cards are on the right where people read from right to left.
        all.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(Lang.Flow)) { Source = Lang.Current });
        Content = all;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            // Cards must not get into the next snip.
            Native.SetWindowDisplayAffinity(handle, Native.ExcludeFromCapture);
            HwndSource.FromHwnd(handle).AddHook(LeaveFocus);
        };
        PreviewKeyDown += (_, e) => e.Handled = Keyboard.FocusedElement is SnipCard card && card.Press(e.Key, Keyboard.Modifiers);
    }

    internal IEnumerable<SnipCard> Cards => stack.Children.OfType<SnipCard>().Where(c => !c.Leaving);
    internal bool AreHidden => hidden;
    /// <summary>What was closed last, a card or a pin.</summary>
    internal PaintDocument? Last { get; set; }
    /// <summary>There is a card to look at: a hidden one, or the one that was closed last.</summary>
    public bool CanBringBack => hidden || Last != null || stack.Children.Count > 0;

    /// <summary>A click on a card must not take the focus, so that the user can paste at once. A right click may, because its menu needs that to close again.</summary>
    nint LeaveFocus(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int mouseActivate = 0x21, noActivate = 3, rightDown = 0x204;
        if (message != mouseActivate || IsActive || (l >> 16 & 0xFFFF) == rightDown) return 0;
        handled = true;
        return noActivate;
    }

    /// <summary>Shows a card for a finished snip on the monitor with the pointer.</summary>
    public void Add(PaintDocument picture)
    {
        new WindowInteropHelper(this).EnsureHandle();
        Place();
        Put(picture);
        Show();
        ShowAgain();
    }

    /// <summary>Brings hidden cards back, or else the one that was closed last. The keyboard then works on them.</summary>
    public void BringBack()
    {
        if (!hidden && Last is { } picture)
        {
            Last = null;
            Add(picture);
        }
        else ShowAgain();
        Activate();
        Cards.FirstOrDefault()?.Focus();
    }

    void Place()
    {
        var at = Forms.Cursor.Position;
        var work = Forms.Screen.FromPoint(at).WorkingArea;
        double scale = Native.ScaleAt(at.X, at.Y);
        Height = work.Height / scale;
        int width = (int)(Whole * scale);
        var area = new Int32Rect(Lang.Current.RightToLeft ? work.Right - width : work.X, work.Y, width, work.Height);
        Native.Place(this, area);
        // Coming to a monitor with another scaling, the window was resized once more by that.
        Native.Place(this, area);
    }

    /// <summary>Puts a card on top of the others. The oldest one goes when there is no more room.</summary>
    internal SnipCard Put(PaintDocument picture)
    {
        var card = new SnipCard(this, picture) { Margin = new Thickness(0, 0, 0, Gap) };
        stack.Children.Insert(0, card);
        int room = double.IsNaN(Height) ? 3 : Math.Max(1, (int)((Height - Edge) / (SnipCard.High + Gap)));
        foreach (var old in Cards.Skip(room).ToList()) old.Leave();
        MarkNewest();
        card.Arrive();
        card.Count(!InUse);
        return card;
    }

    /// <summary>Someone is at the cards, or has put them away for later. None may go then, because the others would move away from under the pointer.</summary>
    bool InUse => hidden || Cards.Any(c => c.InUse);

    /// <summary>Lets the time of all cards run, or stops it while they are in use. After that it starts anew.</summary>
    internal void Count()
    {
        bool run = !InUse;
        foreach (var card in Cards) card.Count(run);
    }

    /// <summary>Takes a card out once it has faded. The ones above it move down.</summary>
    internal void Remove(SnipCard card)
    {
        int at = stack.Children.IndexOf(card);
        if (at < 0) return;
        Last = card.Picture;
        bool focused = card.IsKeyboardFocused;
        stack.Children.RemoveAt(at);
        foreach (var above in stack.Children.OfType<SnipCard>().Take(at)) above.MoveDown(SnipCard.High + Gap);
        MarkNewest();
        if (focused) Cards.ElementAtOrDefault(Math.Min(at, Cards.Count() - 1))?.Focus();
        // The pointer may have been at the card that went.
        Count();
        if (stack.Children.Count > 0) return;
        // The next card must not start out hidden.
        ShowAgain();
        // An empty window would still cost memory for its picture.
        Hide();
    }

    void MarkNewest()
    {
        var cards = Cards.ToList();
        foreach (var card in cards) card.IsNewest = cards.Count > 1 && card == cards[0];
    }

    /// <summary>Takes the cards off the screen while something works on what lies below them.</summary>
    public void StepAside(bool aside)
    {
        if (aside) Hide(); else if (stack.Children.Count > 0) Show();
    }

    double Out => stack.Children.Count * (SnipCard.High + Gap) + Edge;

    /// <summary>Moves the cards out of the way, down to a small tab.</summary>
    internal void HideCards()
    {
        wheel = 0;
        if (hidden || stack.Children.Count == 0) return;
        hidden = true;
        Count();
        Motion.Run(shift, TranslateTransform.YProperty, Out, Motion.Calm, done: () =>
        {
            // They may be on their way back already.
            if (!hidden) return;
            stack.Visibility = Visibility.Hidden;
            tab.Visibility = Visibility.Visible;
            Motion.Run((TranslateTransform)tab.RenderTransform, TranslateTransform.YProperty, 0, Motion.Vanish, Motion.Quick, from: tab.Height);
        });
    }

    internal void ShowAgain()
    {
        if (!hidden) return;
        hidden = false;
        Count();
        tab.Visibility = Visibility.Collapsed;
        stack.Visibility = Visibility.Visible;
        Motion.Run(shift, TranslateTransform.YProperty, 0, Motion.Calm);
    }
}

/// <summary>A small picture of a snip. Its buttons show while the pointer is on it, and the picture can be dragged into other programs.</summary>
sealed class SnipCard : Grid
{
    public const double Wide = 224, High = 160;
    const double Corner = 14, Pale = 0.45;

    readonly CardWindow window;
    readonly BitmapSource image;
    /// <summary>Made ahead, because packing a large picture would hold up the start of a drag.</summary>
    readonly Task<byte[]> png;
    readonly Grid veil = new() { Opacity = 0, IsHitTestVisible = false, CacheMode = new BitmapCache() }, tools = new() { Opacity = 0, IsHitTestVisible = false };
    readonly TextBlock message = new() { Opacity = 0, IsHitTestVisible = false, Foreground = Brushes.White, FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
    readonly Border ring = new() { CornerRadius = new CornerRadius(Corner), BorderBrush = Brushes.White, BorderThickness = new Thickness(2.5), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly TranslateTransform place = new();
    readonly ScaleTransform size = new();
    readonly DispatcherTimer clock = new();
    EditorWindow? editor;
    Point? pressed;
    /// <summary>A window of Windows that belongs to this card is open, for saving or sharing.</summary>
    bool asking;
    bool busy, dragging, fading;

    /// <summary>The snip with everything drawn on it still editable.</summary>
    public PaintDocument Picture { get; }
    /// <summary>It is fading out and no longer counts.</summary>
    internal bool Leaving { get; private set; }
    internal bool IsNewest { set => ring.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    public SnipCard(CardWindow window, PaintDocument picture)
    {
        (this.window, Picture, image) = (window, picture, picture.Flatten());
        png = Task.Run(() => ImageActions.Png(image));
        (Width, Height) = (Wide, High);
        Focusable = true;
        FocusVisualStyle = (Style)FindResource("CardFocus");
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new TransformGroup { Children = { size, place } };
        Cursor = Cursors.Hand;
        this.SetBinding(AutomationProperties.NameProperty, Bind("Snip"));
        this.SetBinding(ToolTipProperty, Bind("Drag the picture into another program. {0} keeps the card.", "Ctrl"));
        ToolTipService.SetInitialShowDelay(this, 900);
        // At the pointer it would cover the buttons.
        ToolTipService.SetPlacement(this, PlacementMode.Right);

        var small = Small(image);
        // A picture is never mirrored, whatever the language.
        var body = new Grid { FlowDirection = FlowDirection.LeftToRight, Clip = new RectangleGeometry(new Rect(0, 0, Wide, High), Corner, Corner) };
        body.Children.Add(Show(small));
        var blurred = Show(small);
        // It is blurred once and kept, because blurring anew for every frame would be slow. The edges would be see-through, so they lie outside.
        blurred.Effect = new BlurEffect { Radius = 16 };
        blurred.Margin = new Thickness(-14);
        veil.Children.Add(blurred);
        veil.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xA6, 0x10, 0x10, 0x12)) });
        body.Children.Add(veil);

        var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Word("Copy", () => Copy(Native.CtrlHeld)));
        words.Children.Add(Word("Save", () => Save(Native.CtrlHeld)));
        tools.Children.Add(words);
        tools.Children.Add(Round("\uE711", "Close", HorizontalAlignment.Left, VerticalAlignment.Top, Leave));
        tools.Children.Add(Round("\uE718", "Pin to the screen", HorizontalAlignment.Right, VerticalAlignment.Top, () => Pin(Native.CtrlHeld)));
        tools.Children.Add(Round("\uE70F", "Open in editor", HorizontalAlignment.Left, VerticalAlignment.Bottom, Edit));
        tools.Children.Add(Round("\uE72D", "Share", HorizontalAlignment.Right, VerticalAlignment.Bottom, Share));

        Children.Add(new Border { CornerRadius = new CornerRadius(Corner), Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x26)), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 8, Direction = 270, Opacity = 0.4 } });
        foreach (var part in new UIElement[] { body, message, tools, ring }) Children.Add(part);
        ContextMenu = MakeMenu(
            ("Copy", "Ctrl+C", () => Copy(false)), ("Save", "Ctrl+S", () => Save(false)), ("Pin to the screen", "P", () => Pin(false)), ("Open in editor", "Ctrl+E", Edit),
            ("Get text from picture", "Ctrl+T", ReadText), ("Share", "", Share),
            null,
            ("Hide the cards", "Esc", window.HideCards), ("Close", "Del", Leave));

        // Windows does not tell when its share window closes, but the pointer only gets here after that.
        MouseEnter += (_, _) => { asking = false; Refresh(); };
        MouseLeave += (_, _) => Refresh();
        IsKeyboardFocusedChanged += (_, _) => Refresh();
        ContextMenu.Closed += (_, _) => Refresh();
        clock.Tick += (_, _) => { if (fading || !Motion.On) Leave(); else FadeAway(); };
    }

    /// <summary>No more pixels than the card can show, also on a monitor with large scaling.</summary>
    static BitmapSource Small(BitmapSource image)
    {
        double scale = 2 * Math.Max(Wide / image.PixelWidth, High / image.PixelHeight);
        return scale >= 1 ? image : Imaging.Scale(image, Math.Max(1, (int)(image.PixelWidth * scale)), Math.Max(1, (int)(image.PixelHeight * scale)));
    }

    /// <summary>A large picture fills the card from its top left corner. A small one is not enlarged and stays in the middle.</summary>
    static Image Show(BitmapSource image)
    {
        var view = new Image
        {
            Source = image, Stretch = Stretch.UniformToFill, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = image.PixelWidth < Wide ? HorizontalAlignment.Center : HorizontalAlignment.Left, VerticalAlignment = image.PixelHeight < High ? VerticalAlignment.Center : VerticalAlignment.Top,
        };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        return view;
    }

    Button Word(string text, Action click)
    {
        var button = new Button { Style = (Style)FindResource("CardWord"), Margin = new Thickness(0, 4, 0, 4) };
        button.SetBinding(ContentControl.ContentProperty, Bind(text));
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A round button in a corner of a card or a pin.</summary>
    internal static Button Round(object icon, string name, HorizontalAlignment x, VerticalAlignment y, Action click)
    {
        var button = new Button { Style = (Style)Application.Current.FindResource("CardIcon"), Content = icon, HorizontalAlignment = x, VerticalAlignment = y };
        button.SetBinding(ToolTipProperty, Bind(name));
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>The right-click menu of a card or a pin.</summary>
    /// <param name="items">Text, shortcut and what it does. Null draws a line.</param>
    internal static ContextMenu MakeMenu(params (string Text, string Keys, Action Click)?[] items)
    {
        var menu = new ContextMenu();
        menu.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(Lang.Flow)) { Source = Lang.Current });
        foreach (var entry in items)
        {
            if (entry is not { } known) { menu.Items.Add(new Separator()); continue; }
            var item = new MenuItem();
            item.SetBinding(HeaderedItemsControl.HeaderProperty, Bind(known.Text));
            if (known.Keys != "") item.SetBinding(MenuItem.InputGestureTextProperty, Bind("", known.Keys));
            item.Click += (_, _) => known.Click();
            menu.Items.Add(item);
        }
        return menu;
    }

    /// <summary>Keys for a card that has the focus. False when they mean nothing here.</summary>
    internal bool Press(Key key, ModifierKeys held)
    {
        Action? action = (held, key) switch
        {
            (ModifierKeys.Control, Key.C) => () => Copy(false),
            (ModifierKeys.Control, Key.S) => () => Save(false),
            (ModifierKeys.Control, Key.E) or (ModifierKeys.None, Key.Enter) => Edit,
            (ModifierKeys.Control, Key.T) => ReadText,
            (ModifierKeys.None, Key.P) => () => Pin(false),
            (ModifierKeys.None, Key.Delete) => Leave,
            (ModifierKeys.None, Key.Escape) => window.HideCards,
            _ => null,
        };
        if (!busy) action?.Invoke();
        return action != null;
    }

    /// <summary>Without this a screen reader would not find the card, because a plain panel has nothing to say.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // ---- Look --------------------------------------------------------------------------------------------------

    /// <summary>Shows or hides the buttons, and makes the card pale while its picture is open in an editor.</summary>
    void Refresh()
    {
        bool near = (IsMouseOver || IsKeyboardFocused) && !dragging && !Leaving, buttons = near && !busy;
        void Fade(UIElement part, bool on) => Motion.Run(part, OpacityProperty, on ? 1 : 0, on ? Motion.PointAt : Motion.Leave, Motion.Quick);
        Fade(veil, buttons || busy);
        Fade(tools, buttons);
        Fade(message, busy);
        tools.IsHitTestVisible = buttons;
        if (!Leaving) Motion.Run(this, OpacityProperty, dragging || editor != null && !near ? Pale : 1, Motion.Leave, Motion.Quick);
        window.Count();
    }

    /// <summary>The pointer, the keyboard or the menu is at this card.</summary>
    internal bool InUse => IsMouseOver || IsKeyboardFocused || dragging || ContextMenu.IsOpen;

    /// <summary>Lets the time run after which the card goes by itself, or stops it. A card with something open or to say stays.</summary>
    internal void Count(bool run)
    {
        run &= !busy && !asking && editor == null;
        // Time that runs already goes on, or each new card would keep the older ones.
        if (run == clock.IsEnabled) return;
        if (run)
        {
            clock.Interval = TimeSpan.FromMilliseconds(Motion.On ? Motion.Rest : Motion.Rest + Motion.Fade);
            clock.Start();
            return;
        }
        clock.Stop();
        if (fading) Motion.Run(this, OpacityProperty, 1, Motion.Leave, Motion.Quick);
        fading = false;
    }

    void FadeAway()
    {
        fading = true;
        Motion.Run(this, OpacityProperty, 0, Motion.Fade);
        // Leaving takes a moment of its own.
        clock.Interval = TimeSpan.FromMilliseconds(Motion.Fade - Motion.Vanish);
    }

    internal void Arrive()
    {
        Motion.Run(this, OpacityProperty, 1, Motion.Appear, from: 0);
        Motion.Run(place, TranslateTransform.XProperty, 0, Motion.Lively, from: -70);
    }

    /// <summary>Moves down into its new place, from where it was.</summary>
    internal void MoveDown(double by) => Motion.Run(place, TranslateTransform.YProperty, 0, Motion.Calm, from: place.Y - by);

    /// <summary>Fades out and goes.</summary>
    internal void Leave()
    {
        if (Leaving) return;
        Leaving = true;
        clock.Stop();
        IsHitTestVisible = false;
        foreach (var side in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Motion.Run(size, side, 0.8, Motion.Vanish, Motion.Away);
        Motion.Run(this, OpacityProperty, 0, Motion.Vanish, Motion.Away, done: () => window.Remove(this));
    }

    /// <summary>Tells on the card itself that something worked. Then the card goes, unless it is to be kept.</summary>
    internal void Say(string text, bool keep)
    {
        message.Text = $"\u2713 {text}";
        busy = true;
        Refresh();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Motion.Message) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            busy = false;
            if (keep) Refresh(); else Leave();
        };
        timer.Start();
    }

    // ---- Actions -----------------------------------------------------------------------------------------------

    void Copy(bool keep)
    {
        if (ImageActions.Copy(image)) Say(T("Copied the picture"), keep);
    }

    void Save(bool keep)
    {
        bool saved;
        asking = true;
        Refresh();
        try { saved = ImageActions.SaveAs(Picture, window) != null; }
        finally
        {
            asking = false;
            Refresh();
        }
        if (saved) Say(T("Saved"), keep);
    }

    void Pin(bool keep)
    {
        App.Current.Pin(Picture);
        if (!keep) Leave();
    }

    void Edit()
    {
        if (editor == null)
        {
            // With a history of its own, so that the card keeps the snip as it was taken.
            editor = App.Current.OpenEditor(new PaintDocument(Picture.Width, Picture.Height, Picture.Layers));
            editor.Closed += Closed;
            void Closed(object? sender, EventArgs e) { editor = null; Refresh(); }
        }
        else
        {
            if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
            editor.Activate();
        }
        Refresh();
    }

    async void ReadText() => await ImageActions.ShowText(image);

    async void Share()
    {
        asking = true;
        Refresh();
        // Windows only shows its share window for the one in front.
        window.Activate();
        await ImageActions.Share(image, window);
    }

    // ---- Dragging out ------------------------------------------------------------------------------------------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        pressed = e.GetPosition(this);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        // A plain click on a pale card brings its editor to the front.
        if (pressed != null && editor != null) Edit();
        pressed = null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.LeftButton != MouseButtonState.Pressed) pressed = null;
        if (pressed is not { } start || busy) return;
        var way = e.GetPosition(this) - start;
        if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        pressed = null;
        DragOut();
    }

    /// <summary>The picture as a file, which is what nearly all programs take.</summary>
    internal DataObject Data() => new(DataFormats.FileDrop, new[] { ImageActions.TempFile(png.Result) });

    void DragOut()
    {
        dragging = true;
        Refresh();
        bool taken, keep;
        try { taken = DragPicture.Carry(this, Small(image), Data(), out keep); }
        finally
        {
            dragging = false;
            Refresh();
        }
        if (taken && !keep) Leave();
    }
}

/// <summary>The picture beside the pointer during a drag, which WPF does not show by itself.</summary>
sealed class DragPicture : FloatingWindow
{
    const double Wide = SnipCard.Wide * 0.6, High = SnipCard.High * 0.6;

    public DragPicture(BitmapSource image)
    {
        (Width, Height) = (Wide, High);
        Opacity = 0.85;
        Content = new Image { Source = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        // The window below the pointer has to be the one that gets the picture.
        SourceInitialized += (_, _) => Native.MakeClickThrough(this);
        new WindowInteropHelper(this).EnsureHandle();
        Follow();
        Show();
    }

    /// <summary>Drags a picture out of SnipPro. True when a program took it.</summary>
    /// <param name="keep">Ctrl was held when it was dropped.</param>
    public static bool Carry(UIElement from, BitmapSource image, DataObject data, out bool keep)
    {
        bool held = false;
        var shown = new DragPicture(image);
        // Windows asks this again and again while the mouse moves.
        void Follow(object sender, QueryContinueDragEventArgs e)
        {
            held = Native.CtrlHeld;
            shown.Follow();
        }
        from.QueryContinueDrag += Follow;
        try { return DragDrop.DoDragDrop(from, data, DragDropEffects.Copy) != DragDropEffects.None; }
        finally
        {
            from.QueryContinueDrag -= Follow;
            shown.Close();
            keep = held;
        }
    }

    public void Follow()
    {
        var at = Forms.Cursor.Position;
        double scale = Native.ScaleAt(at.X, at.Y);
        Native.Place(this, new Int32Rect(at.X + (int)(14 * scale), at.Y + (int)(14 * scale), (int)(Wide * scale), (int)(High * scale)));
    }
}

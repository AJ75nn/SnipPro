using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace SnipPro;

sealed class Launcher : Window
{
    static readonly string[] Modes = ["area","window","screen","free"];
    static readonly string[] Labels = ["Rectangle","Window","Full screen","Freeform"];
    readonly StackPanel items = new() { Spacing = 2, Margin = new(0,0,0,8) };
    readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    readonly Button head, pin, mode, delay;
    public event Action? ChoicesChanged;
    public Launcher(Action snip, Action edit, Action<int> settings)
    {
        Title = "SnipPro";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        RequestedThemeVariant = ThemeVariant.Dark;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; CanResize = false;
        Width = 54; SizeToContent = SizeToContent.Height;
        bool placed = false;
        Opened += (_, _) =>
        {
            if (placed || Screens.ScreenFromWindow(this) is not { } screen) return;
            placed = true;
            var work = screen.WorkingArea;
            Position = new(work.Right - (int)(72 * RenderScaling), work.Y + Math.Max(0,(work.Height - (int)(414 * RenderScaling))/2));
        };
        var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var shell = Ui.Bar(root);
        shell.Padding = default; shell.CornerRadius = new(27);
        Content = shell;
        head = Ui.Button("mark", T("Collapse"), () => Fold(items.IsVisible));
        head.Background = new SolidColorBrush(0xff6462f0);
        head.Foreground = Brushes.White;
        head.Width = head.Height = 40; head.Margin = new(6); head.CornerRadius = new(20);
        root.Children.AddRange([head, items]);
        Point? origin = null;
        PointerPressedEventArgs? down = null;
        head.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(head).Properties.IsLeftButtonPressed) { origin = e.GetPosition(head); down = e; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        head.PointerMoved += (_, e) =>
        {
            if (origin is not { } start || !e.GetCurrentPoint(head).Properties.IsLeftButtonPressed || ((Vector)(e.GetPosition(head) - start)).Length < 4) return;
            origin = null;
            if (down != null) BeginMoveDrag(down);
        };
        head.PointerCaptureLost += (_, _) => origin = null;
        Button Add(string icon, string title, Action click)
        {
            var b = Ui.Button(icon, T(title), click);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.CornerRadius = new(20);
            items.Children.Add(b);
            return b;
        }
        void Line() => items.Children.Add(new Border { Height = 1, Width = 26, Margin = new(0,5), Background = new SolidColorBrush(0x40808080) });
        var camera = Add("camera", "Take a picture", snip);
        camera.Width = camera.Height = 40;
        camera.Background = Brushes.White; camera.Foreground = Brushes.Black;
        var video = Add("video", "Recording settings", () => settings(4));
        video.Width = video.Height = 40;
        video.Background = new SolidColorBrush(0xffff3b30); video.Foreground = Brushes.White;
        Line();
        mode = Add("area", "What to snip", ChooseMode);
        delay = Add("delay", "Delay before the snip", ChooseDelay);
        Line();
        Add("brush", "Edit Mode", edit);
        Add("settings", "Settings", () => settings(0));
        pin = Add("pin", "Pin to the screen", () => Change(Preferences.Current with { Pinned = !Preferences.Current.Pinned }));
        Add("close", "Close", Hide);
        Refresh();
        rest.Tick += (_, _) =>
        {
            rest.Stop();
            if (!Preferences.Current.Pinned && !IsPointerOver && mode.ContextMenu?.IsOpen != true && delay.ContextMenu?.IsOpen != true) Fold(true);
        };
        PointerEntered += (_, _) => { rest.Stop(); if (!items.IsVisible) Fold(false); };
        PointerExited += (_, _) => rest.Start();
        Closed += (_, _) => rest.Stop();
    }

    void Fold(bool fold)
    {
        items.IsVisible = !fold;
        ToolTip.SetTip(head, T(fold ? "Show all the tools for drawing and editing" : "Collapse"));
    }
    void Change(Preferences p) { p.Save(); Refresh(); ChoicesChanged?.Invoke(); }
    internal void Refresh()
    {
        RefreshChoices(mode,delay);
        pin.Background = Preferences.Current.Pinned ? new SolidColorBrush(0xff5451d6) : Brushes.Transparent;
    }
    internal static void RefreshChoices(Button mode, Button delay)
    {
        var p = Preferences.Current;
        mode.Content = Ui.Picture(Modes[(int)p.Mode]);
        delay.Content = p.Delay == 0 ? Ui.Picture("delay") : new TextBlock { Text = $"{p.Delay} s" };
    }
    static void Menu(Button owner, IEnumerable<(string Label, bool Selected, Action Click)> entries)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Right, FlowDirection = Flow };
        foreach (var entry in entries)
        {
            var item = new MenuItem { Header = entry.Label, ToggleType = MenuItemToggleType.Radio, IsChecked = entry.Selected };
            item.Click += (_, _) => entry.Click();
            menu.Items.Add(item);
        }
        owner.ContextMenu = menu;
        menu.Open(owner);
    }
    void ChooseMode() => ModeMenu(mode, Change);
    void ChooseDelay() => DelayMenu(delay, Change);
    internal static void ModeMenu(Button b, Action<Preferences> change) => Menu(b, Enum.GetValues<SnipMode>().Select(m =>
        (T(Labels[(int)m]), Preferences.Current.Mode == m, (Action)(() => change(Preferences.Current with { Mode = m })))));
    internal static void DelayMenu(Button b, Action<Preferences> change) => Menu(b, new[] { 0,3,5,10 }.Select(d =>
        (d == 0 ? T("No delay") : T("In {0} seconds", d), Preferences.Current.Delay == d, (Action)(() => change(Preferences.Current with { Delay = d })))));
}

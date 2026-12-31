using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>What is snipped next, and after how many seconds. The start screen and all editor windows share it.</summary>
static class SnipChoice
{
    public static SnipMode Mode;
    public static int Delay;

    /// <summary>Lets the menus of two buttons change it.</summary>
    /// <param name="place">Where the menus open.</param>
    public static void Offer(Button mode, Button delay, PlacementMode place, Action changed)
    {
        void Add(Button button, Action<string> choose)
        {
            button.Click += (_, _) =>
            {
                (button.ContextMenu.PlacementTarget, button.ContextMenu.Placement) = (button, place);
                button.ContextMenu.IsOpen = true;
            };
            button.ContextMenu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, e) => { choose((string)((MenuItem)e.OriginalSource).Tag); changed(); }));
        }
        Add(mode, tag => Mode = Enum.Parse<SnipMode>(tag));
        Add(delay, tag => Delay = int.Parse(tag));
    }

    /// <summary>Shows it on the buttons and in their menus.</summary>
    /// <param name="video">Only what can be recorded is offered.</param>
    public static void Show(Button mode, TextBlock icon, Button delay, UIElement none, TextBlock seconds, bool video)
    {
        foreach (var item in mode.ContextMenu.Items.OfType<MenuItem>())
        {
            var kind = Enum.Parse<SnipMode>((string)item.Tag);
            item.IsChecked = kind == Mode;
            item.Visibility = !video || OverlayWindow.CanRecord(kind) ? Visibility.Visible : Visibility.Collapsed;
            if (kind == Mode) icon.Text = ((TextBlock)item.Icon).Text;
        }
        foreach (var item in delay.ContextMenu.Items.OfType<MenuItem>()) item.IsChecked = (string)item.Tag == Delay.ToString();
        none.Visibility = Delay == 0 ? Visibility.Visible : Visibility.Collapsed;
        seconds.Visibility = Delay > 0 ? Visibility.Visible : Visibility.Collapsed;
        seconds.Text = Ltr($"{Delay} s");
    }
}

/// <summary>The start screen: a bar with only what starts a snip or a recording, and the way to everything else.</summary>
sealed partial class StartWindow : Capsule
{
    const string PlaceSetting = "StartPlace";

    public StartWindow()
    {
        InitializeComponent();
        Assemble(Shell, Head, Controls, PinButton, "StartPinned");
        SnipChoice.Offer(ModeButton, DelayButton, PlacementMode.Right, ShowChoice);
        ShowChoice();
        // An editor may have changed it.
        Activated += (_, _) => ShowChoice();
        // The keys can change while it is open.
        CaptureButton.ToolTipOpening += (_, _) => CaptureButton.ToolTip = $"{T("Take a picture")}\n{EditorWindow.HotkeyHint}";
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) App.Current.OpenFiles(files); };
        Loaded += (_, _) => PlaceFirst();
    }

    protected override string Summary => $"SnipPro\n{EditorWindow.HotkeyHint}";

    void ShowChoice() => SnipChoice.Show(ModeButton, ModeIcon, DelayButton, NoDelay, DelayText, video: false);

    /// <summary>Where it was the last time, or else at the right edge of the monitor with the mouse pointer.</summary>
    void PlaceFirst()
    {
        if ((Registry.GetValue(Lang.SettingsKey, PlaceSetting, null) as string)?.Split(' ') is [var left, var top] && int.TryParse(left, out int x) && int.TryParse(top, out int y))
        {
            PlaceAt(new Point(x, y), Native.ScaleAt(x, y));
            return;
        }
        var work = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        double scale = Native.ScaleAt(work.X + work.Width / 2, work.Y + work.Height / 2);
        var size = SizeAt(scale);
        PlaceAt(new Point(work.Right - size.Width - Math.Round(24 * scale), work.Y + Math.Round((work.Height - size.Height) / 2)), scale);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (IsLoaded) Registry.SetValue(Lang.SettingsKey, PlaceSetting, $"{Circle.X} {Circle.Y}");
    }

    void Capture_Click(object sender, RoutedEventArgs e) => App.Current.Capture(SnipChoice.Mode, SnipChoice.Delay, hideEditors: true);
    // Only straight areas can be recorded.
    void Record_Click(object sender, RoutedEventArgs e) => App.Current.Capture(OverlayWindow.CanRecord(SnipChoice.Mode) ? SnipChoice.Mode : SnipMode.Rectangle, SnipChoice.Delay, hideEditors: true, record: true);
    void Edit_Click(object sender, RoutedEventArgs e) => App.Current.OpenEditor();
    void Settings_Click(object sender, RoutedEventArgs e) => App.Current.ShowSettings();
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}

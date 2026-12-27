using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>Tray icon, hotkey and the flow from capture to editor.</summary>
public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>The startup entry in store/AppxManifest.xml.</summary>
    internal const string StartupId = "SnipPro";

    /// <summary>Whether this is the app from the Store. A program can also carry the identity of the packaged one that started it, so the folder counts too.</summary>
    internal static bool InPackage { get; } = Native.PackageFolder() is { } folder && AppContext.BaseDirectory.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    Mutex? running;
    EventWaitHandle? wake;
    Forms.NotifyIcon? tray;
    HwndSource? front;
    OverlayWindow? overlay;
    KeyCatcher? keys;
    CardWindow? cards;
    bool busy;

    const int HotkeyId = 1, SignalId = 2;

    static Shortcut? hotkey;
    /// <summary>The keys that start a snip, or null when other programs have them.</summary>
    internal static string? HotkeyName => hotkey?.ToString();

    internal static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Lang.UseChoice();
        if (Registry.GetValue(Lang.SettingsKey, "View", null) is int view) EditorWindow.View = (Aids)view;
        running = new Mutex(true, "SnipPro.Running", out bool first);
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, "SnipPro.Wake");
        // The startup entry of the packaged app can't be given arguments.
        bool quiet = e.Args.Contains("--tray") || InPackage && AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask;
        if (!first)
        {
            // Already in the tray: ask that copy to show itself instead. Not when Windows starts both the downloaded app and the one from the Store.
            if (!quiet) wake.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(() => OpenEditor()), null, -1, false);

        // A failure must never leave the full-screen overlay stuck on top of everything.
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            busy = false;
            foreach (var w in Windows.OfType<OverlayWindow>().ToList()) w.Close();
            Message.Show(T("Something went wrong: {0}", x.Exception.Message), MessageBoxImage.Error);
        };

        // Not in App.xaml: there the application's own resources would replace the theme's.
        ThemeMode = ThemeMode.System;
        ImageActions.DeleteTempFiles();
        RegisterHotkey();
        CreateTray();
        if (!quiet) OpenEditor();
    }

    void RegisterHotkey()
    {
        ComponentDispatcher.ThreadFilterMessage += (ref MSG msg, ref bool handled) =>
        {
            if (handled || msg.message != Native.WmHotkey) return;
            handled = true;
            if (Windows.OfType<ShortcutDialog>().FirstOrDefault() is { } dialog) dialog.Show(msg.wParam == SignalId ? Shortcut.PrintScreen : hotkey!.Value);
            else Capture(SnipMode.Rectangle);
        };
        if (Native.RegisterHotKey(0, SignalId, Native.ModNoRepeat, KeyCatcher.Signal))
            keys = new KeyCatcher(Native.VkSnapshot, () => ThreadPool.QueueUserWorkItem(_ => Native.PressKey(KeyCatcher.Signal)));
        // Keys the user chose are not replaced by others, because those may be meant for another program.
        _ = Shortcut.Parse(Registry.GetValue(Lang.SettingsKey, "Shortcut", null) as string) is { } chosen ? UseKeys(chosen) : Shortcut.Defaults.Any(UseKeys);
    }

    /// <summary>Switches to other keys. When they are taken, the old ones stay and the result is false.</summary>
    bool UseKeys(Shortcut wanted)
    {
        if (hotkey != null) Native.UnregisterHotKey(0, HotkeyId);
        bool free = wanted.Register(HotkeyId);
        if (free) hotkey = wanted; else hotkey?.Register(HotkeyId);
        CatchPrintScreen();
        return free;
    }

    /// <summary>PrtScn is only kept from Windows while it starts a snip, or while the user may choose it.</summary>
    void CatchPrintScreen()
    {
        if (hotkey == Shortcut.PrintScreen || Windows.OfType<ShortcutDialog>().Any()) keys?.Start(); else keys?.Stop();
    }

    /// <summary>Opens the settings, over an editor or in the middle of the screen. They hold nothing unsaved, so an open window is replaced.</summary>
    internal void ShowSettings(Window? owner = null)
    {
        Windows.OfType<SettingsWindow>().FirstOrDefault()?.Close();
        var settings = new SettingsWindow { Owner = owner, ShowInTaskbar = owner == null, WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
        settings.Show();
        settings.Activate();
    }

    /// <summary>Windows never sees what a packaged app writes to the registry, so that one has an entry among the startup apps instead.</summary>
    internal static async Task<bool> StartsWithWindows()
    {
        if (InPackage) return IsOn((await StartupTask.GetAsync(StartupId)).State);
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("SnipPro") != null;
    }

    internal static async Task StartWithWindows(bool start)
    {
        if (InPackage)
        {
            var entry = await StartupTask.GetAsync(StartupId);
            if (!start) entry.Disable();
            // What was switched off in the settings of Windows can only be switched on there.
            else if (!IsOn(await entry.RequestEnableAsync())) Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
            return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (start) key.SetValue("SnipPro", $"\"{Environment.ProcessPath}\" --tray");
        else key.DeleteValue("SnipPro", false);
    }

    static bool IsOn(StartupTaskState state) => state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;

    /// <summary>Whether each snip leaves a card. Switching it off also takes away the ones that are there.</summary>
    internal static bool LeavesCards
    {
        get => Registry.GetValue(Lang.SettingsKey, "Cards", null) is not 0;
        set
        {
            Registry.SetValue(Lang.SettingsKey, "Cards", value ? 1 : 0);
            if (!value) foreach (var open in Application.Current.Windows.OfType<CardWindow>().ToList()) open.Close();
        }
    }

    /// <summary>The area of the last snip, in pixels of the whole desktop. Kept for the next start.</summary>
    internal static Int32Rect? LastArea
    {
        get
        {
            var parts = (Registry.GetValue(Lang.SettingsKey, "LastArea", null) as string)?.Split(',').Select(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0).ToArray();
            return parts is [var x, var y, > 0 and var width, > 0 and var height] ? new Int32Rect(x, y, width, height) : null;
        }
        set { if (value is { } area) Registry.SetValue(Lang.SettingsKey, "LastArea", area.ToString(CultureInfo.InvariantCulture)); }
    }

    internal void ChangeShortcut(Window owner)
    {
        var dialog = new ShortcutDialog(hotkey, UseKeys) { Owner = owner };
        CatchPrintScreen();
        if (dialog.ShowDialog() == true)
        {
            Registry.SetValue(Lang.SettingsKey, "Shortcut", HotkeyName!);
            NameTray();
            foreach (var editor in Windows.OfType<EditorWindow>()) editor.ShowShortcut();
        }
        CatchPrintScreen();
    }

    void CreateTray()
    {
        using var icon = GetResourceStream(new Uri("pack://application:,,,/SnipPro;component/app.ico")).Stream;
        tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Visible = true };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Capture(SnipMode.Rectangle);
            else if (e.Button == Forms.MouseButtons.Right) OpenTrayMenu();
        };
        NameTray();
        Lang.Changed += NameTray;
    }

    void NameTray() => tray!.Text = HotkeyName == null ? "SnipPro" : $"SnipPro\n{T("Press {0} anywhere to snip", Keys(HotkeyName))}";

    void OpenTrayMenu()
    {
        // The menu only gets keys, and closes on a click into another program, while SnipPro is in front.
        // A window that is never seen goes there first, because the menu closes when its own window does.
        const int popup = unchecked((int)0x80000000);
        front ??= new HwndSource(new HwndSourceParameters("SnipPro", 0, 0) { WindowStyle = popup });
        Native.SetForegroundWindow(front.Handle);
        MakeTrayMenu(cards?.CanBringBack == true).IsOpen = true;
    }

    /// <summary>The menu of the tray icon, made anew each time with what is possible right then.</summary>
    internal static ContextMenu MakeTrayMenu(bool canBringBack)
    {
        // The menu needs a moment to fade out, or it is still in the shot.
        static async void Snip(SnipMode mode) { await Task.Delay(250); Current.Capture(mode); }
        var pins = Application.Current.Windows.OfType<PinWindow>().ToList();
        var menu = SnipCard.MakeMenu(
            ("New snip", "", () => Snip(SnipMode.Rectangle)), ("Snip a window", "", () => Snip(SnipMode.Window)), ("Snip the full screen", "", () => Snip(SnipMode.Screen)), ("Snip the last area", "", () => Snip(SnipMode.Last)),
            ("Open editor", "", () => Current.OpenEditor()), ("Bring back the last card", "", () => Current.cards?.BringBack()),
            ("Unlock the pins", "", () => pins.ForEach(p => p.Lock(false))), ("Close all pins", "", () => pins.ForEach(p => p.Leave())),
            null,
            ("Settings", "", () => Current.ShowSettings()), ("Exit", "", () => Current.Exit_Click()));
        MenuItem Item(int at) => (MenuItem)menu.Items[at];
        var (first, again, back, unlock, close) = (Item(0), Item(3), Item(5), Item(6), Item(7));
        first.FontWeight = FontWeights.SemiBold;
        again.IsEnabled = LastArea != null;
        back.IsEnabled = canBringBack;
        back.Visibility = LeavesCards || canBringBack ? Visibility.Visible : Visibility.Collapsed;
        unlock.Visibility = pins.Any(p => p.Locked) ? Visibility.Visible : Visibility.Collapsed;
        close.Visibility = pins.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return menu;
    }

    void Exit_Click()
    {
        // A running recording is finished and saved first.
        if (Windows.OfType<RecordingWindow>().FirstOrDefault() is { } recording) { recording.Stop(); return; }
        // Each editor may still ask about unsaved work, and Cancel there stops the exit.
        foreach (var editor in Windows.OfType<EditorWindow>().ToList())
        {
            editor.Close();
            if (editor.IsLoaded) return;
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        if (hotkey != null) Native.UnregisterHotKey(0, HotkeyId);
        if (keys != null) Native.UnregisterHotKey(0, SignalId);
        // The tray icon is only there in the copy that runs, not in one that just woke it.
        if (tray != null) ImageActions.DeleteTempFiles();
        base.OnExit(e);
    }

    /// <summary>Shows a picture, or a blank canvas, in an unused editor window or a new one. Work in progress is never replaced.</summary>
    internal EditorWindow OpenEditor(PaintDocument? picture = null)
    {
        var editors = Windows.OfType<EditorWindow>().ToList();
        var editor = picture == null ? editors.LastOrDefault() : editors.FirstOrDefault(w => w.IsUntouched);
        editor ??= new EditorWindow();
        if (picture != null) editor.Load(picture);
        editor.Show();
        if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
        editor.Activate();
        return editor;
    }

    internal void EditorClosed()
    {
        if (tray == null || Windows.OfType<EditorWindow>().Any(w => w.IsVisible)) return;
        tray.ShowBalloonTip(3000, T("SnipPro is still running"), HotkeyName == null ? T("Click the tray icon to snip.") : T("Press {0} or click the tray icon to snip.", Keys(HotkeyName)), Forms.ToolTipIcon.None);
    }

    void ShowCard(PaintDocument picture)
    {
        if (LeavesCards) Stack().Add(picture);
    }

    CardWindow Stack()
    {
        if (cards != null) return cards;
        cards = new CardWindow();
        // Alt+F4 closes it for good.
        cards.Closed += (_, _) => cards = null;
        return cards;
    }

    /// <summary>Keeps a picture on top of all other windows.</summary>
    /// <param name="place">Where it was on the screen, or null for the middle.</param>
    internal void Pin(PaintDocument picture, Int32Rect? place = null)
    {
        var pin = new PinWindow(picture, place, Windows.OfType<PinWindow>().Count());
        // It may be the only copy, so after closing it by mistake it comes back as a card.
        pin.Closed += (_, _) => Stack().Last = picture;
        pin.Open();
    }

    /// <summary>The editor that new snips can be added to: the last one with something in it.</summary>
    EditorWindow? OpenPicture => Windows.OfType<EditorWindow>().LastOrDefault(w => !w.IsUntouched);

    /// <summary>Freezes the screen and opens the snipping overlay.</summary>
    /// <param name="addTo">The editor whose picture gets the snip as a new layer.</param>
    internal async void Capture(SnipMode mode, int delay = 0, bool hideEditors = false, bool record = false, EditorWindow? addTo = null)
    {
        if (busy || overlay != null) return;
        busy = true;
        var hidden = new List<Window>();
        try
        {
            if (delay > 0) await CountDown(delay);
            if (hideEditors)
            {
                hidden = [.. Windows.OfType<Window>().Where(w => w is EditorWindow or SettingsWindow && w.IsVisible && w.WindowState != WindowState.Minimized)];
                foreach (var w in hidden) w.Hide();
                // Give the desktop time to finish the closing animation, or the window is still in the shot.
                await Task.Delay(250);
            }
            var desktop = Native.VirtualScreen;
            overlay = new OverlayWindow(Native.GrabScreen(desktop), desktop, Native.OpenWindows(), mode, canAdd: OpenPicture != null, record, adding: addTo != null, LastArea);
        }
        finally
        {
            busy = false;
            if (overlay == null) ShowAgain();
        }
        var closing = overlay;
        overlay.Closed += (_, _) =>
        {
            overlay = null;
            LastArea = closing.Taken;
            if (!closing.KeepDesktop) ShowAgain();
        };
        // One of them may have been closed meanwhile, such as the settings when they were opened anew.
        void ShowAgain() { foreach (var w in hidden.Where(w => Windows.OfType<Window>().Contains(w))) w.Show(); }
        overlay.EditRequested += picture => OpenEditor(picture);
        overlay.Finished += ShowCard;
        overlay.PinRequested += (picture, place) => Pin(picture, place);
        overlay.AddRequested += Add;
        void Add(IReadOnlyList<Layer> parts)
        {
            // It may have been closed while a delay was running.
            var editor = Windows.OfType<EditorWindow>().Contains(addTo) ? addTo! : OpenPicture ?? OpenEditor();
            editor.Show();
            editor.AddSnip(parts);
            editor.Activate();
        }
        overlay.ShareRequested += async picture => await ImageActions.Share(picture.Flatten(), OpenEditor(picture));
        overlay.ScrollRequested += async area =>
        {
            BitmapSource page;
            try
            {
                // A card or a pin above the page would get the wheel, and a pin would be in the picture.
                cards?.StepAside(true);
                foreach (var pin in Windows.OfType<PinWindow>().Where(p => p.IsVisible).ToList())
                {
                    pin.Hide();
                    hidden.Add(pin);
                }
                await Task.Delay(200);
                page = await ScrollCapture.Run(area);
            }
            finally { cards?.StepAside(false); ShowAgain(); }
            if (addTo != null) Add([new Layer("Snip", null, Mark.Picture(page, default))]);
            else OpenEditor(new PaintDocument(page));
        };
        overlay.DelayRequested += (m, seconds) => Capture(m, seconds, hideEditors, record, addTo);
        overlay.RecordRequested += area =>
        {
            if (Windows.OfType<RecordingWindow>().Any()) { ShowAgain(); return; }
            var recording = new RecordingWindow(area);
            recording.Closed += (_, _) => ShowAgain();
            recording.Show();
        };
        overlay.Show();
    }

    /// <summary>Small counter in the corner of the screen. It is invisible to screen capture.</summary>
    static async Task CountDown(int seconds)
    {
        var number = new TextBlock { FontSize = 40, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var window = new Window
        {
            Width = 96, Height = 96, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            Left = SystemParameters.WorkArea.Right - 120, Top = SystemParameters.WorkArea.Bottom - 120,
            Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x26)), Content = number, Title = "SnipPro",
        };
        window.SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, Native.ExcludeFromCapture);
        window.Show();
        for (int left = seconds; left > 0; left--)
        {
            number.Text = left.ToString();
            await Task.Delay(1000);
        }
        window.Close();
        await Task.Delay(100);
    }
}

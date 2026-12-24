using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>Tray icon, hotkey and the flow from capture to editor.</summary>
public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    Mutex? running;
    EventWaitHandle? wake;
    Forms.NotifyIcon? tray;
    OverlayWindow? overlay;
    KeyCatcher? keys;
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
        if (!first)
        {
            // Already in the tray: ask that copy to show itself instead.
            wake.Set();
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
            Message.Show(T("Something went wrong: {0}", x.Exception.Message), Forms.TaskDialogIcon.Error);
        };

        // Not in App.xaml: there the application's own resources would replace the theme's.
        ThemeMode = ThemeMode.System;
        RegisterHotkey();
        CreateTray();
        if (!e.Args.Contains("--tray")) OpenEditor();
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

    internal void ChangeShortcut(Window? owner = null)
    {
        if (Windows.OfType<ShortcutDialog>().FirstOrDefault() is { } open) { open.Activate(); return; }
        var dialog = new ShortcutDialog(hotkey, UseKeys) { Owner = owner, ShowInTaskbar = owner == null };
        CatchPrintScreen();
        if (owner == null) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (dialog.ShowDialog() == true)
        {
            Registry.SetValue(Lang.SettingsKey, "Shortcut", HotkeyName!);
            FillTray();
            foreach (var editor in Windows.OfType<EditorWindow>()) editor.ShowShortcut();
        }
        CatchPrintScreen();
    }

    void CreateTray()
    {
        using var icon = GetResourceStream(new Uri("pack://application:,,,/SnipPro;component/app.ico")).Stream;
        tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Capture(SnipMode.Rectangle); };
        FillTray();
        Lang.Changed += FillTray;
    }

    void FillTray()
    {
        var menu = new Forms.ContextMenuStrip { RightToLeft = Lang.Current.RightToLeft ? Forms.RightToLeft.Yes : Forms.RightToLeft.No };
        menu.Items.Add(T("New snip"), null, (_, _) => Capture(SnipMode.Rectangle)).Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(T("Snip a window"), null, (_, _) => Capture(SnipMode.Window));
        menu.Items.Add(T("Snip the full screen"), null, (_, _) => Capture(SnipMode.Screen));
        menu.Items.Add(T("Open editor"), null, (_, _) => OpenEditor());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem(T("Change shortcut…"), null, (_, _) => ChangeShortcut()) { ShortcutKeyDisplayString = HotkeyName == null ? "" : Keys(HotkeyName) });
        var autostart = new Forms.ToolStripMenuItem(T("Start with Windows")) { CheckOnClick = true };
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) autostart.Checked = key?.GetValue("SnipPro") != null;
        autostart.CheckedChanged += (_, _) =>
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (autostart.Checked) key.SetValue("SnipPro", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("SnipPro", false);
        };
        menu.Items.Add(autostart);
        var languages = new Forms.ToolStripMenuItem(T("Language"));
        foreach (var (code, name) in Choices)
            languages.DropDownItems.Add(new Forms.ToolStripMenuItem(name, null, (_, _) => Lang.Choice = code) { Checked = code == Lang.Choice });
        menu.Items.Add(languages);
        menu.Items.Add(T("Exit"), null, (_, _) => Exit_Click());
        tray!.ContextMenuStrip = menu;
        tray.Text = HotkeyName == null ? "SnipPro" : $"SnipPro\n{T("Press {0} anywhere to snip", Keys(HotkeyName))}";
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

    /// <summary>The editor that new snips can be added to: the last one with something in it.</summary>
    EditorWindow? OpenPicture => Windows.OfType<EditorWindow>().LastOrDefault(w => !w.IsUntouched);

    /// <summary>Freezes the screen and opens the snipping overlay.</summary>
    /// <param name="addTo">The editor whose picture gets the snip as a new layer.</param>
    internal async void Capture(SnipMode mode, int delay = 0, bool hideEditors = false, bool record = false, EditorWindow? addTo = null)
    {
        if (busy || overlay != null) return;
        busy = true;
        var hidden = new List<EditorWindow>();
        try
        {
            if (delay > 0) await CountDown(delay);
            if (hideEditors)
            {
                hidden = [.. Windows.OfType<EditorWindow>().Where(w => w.IsVisible && w.WindowState != WindowState.Minimized)];
                foreach (var w in hidden) w.Hide();
                // Give the desktop time to finish the closing animation, or the window is still in the shot.
                await Task.Delay(250);
            }
            var desktop = Native.VirtualScreen;
            overlay = new OverlayWindow(Native.GrabScreen(desktop), desktop, Native.OpenWindows(), mode, canAdd: OpenPicture != null, record, adding: addTo != null);
        }
        finally
        {
            busy = false;
            if (overlay == null) foreach (var w in hidden) w.Show();
        }
        var closing = overlay;
        overlay.Closed += (_, _) =>
        {
            overlay = null;
            if (!closing.KeepDesktop) ShowAgain();
        };
        void ShowAgain() { foreach (var w in hidden) w.Show(); }
        overlay.EditRequested += picture => OpenEditor(picture);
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
                await Task.Delay(200);
                page = await ScrollCapture.Run(area);
            }
            finally { ShowAgain(); }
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

using System.Diagnostics;
using System.Globalization;
using System.IO;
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
    Launcher? launcher;
    KeyCatcher? keys;
    CardWindow? cards;
    bool busy;

    const int HotkeyId = 1, SignalId = 2, MoreId = 10;

    static Shortcut? hotkey;
    /// <summary>The keys that start a snip, or null when other programs have them.</summary>
    internal static string? HotkeyName => hotkey?.ToString();

    /// <summary>What can have keys of its own besides a new snip. The names are those in the settings.</summary>
    internal static readonly (string Name, string Text, Action<App> Do)[] MoreKeys =
    [
        ("Window", "Snip a window", a => a.Capture(SnipMode.Window)), ("Screen", "Snip the full screen", a => a.Capture(SnipMode.Screen)), ("Last", "Snip the last area", a => a.Capture(SnipMode.Last)),
        ("Text", "Get text from the screen", a => a.Capture(SnipMode.Rectangle, goal: SnipGoal.Text)), ("Pin", "Pin an area of the screen", a => a.Capture(SnipMode.Rectangle, goal: SnipGoal.Pin)),
        ("Video", "Record a video", a => a.Capture(SnipMode.Rectangle, record: true)),
    ];

    static readonly Dictionary<string, Shortcut> more = [];
    internal static Shortcut? KeysFor(string action) => more.TryGetValue(action, out var keys) ? keys : null;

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
            // Already in the tray: ask that copy to open the files, or to show itself. Not when Windows starts both the downloaded app and the one from the Store.
            if ((FileLink.FilesIn(e.Args) is not { Length: > 0 } handed || !FileLink.Send(handed)) && !quiet) wake.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(ShowStart), null, -1, false);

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
        // Looked at before anything new is put there.
        var left = Recovery.Left();
        RegisterHotkey();
        CreateTray();
        FileLink.Listen(OpenFiles);
        if (FileLink.FilesIn(e.Args) is { Length: > 0 } files) OpenFiles(files);
        else if (!quiet) ShowStart();
        undecided = left.Count > 0;
        if (undecided) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Recover(left));
    }

    /// <summary>Offers the work that was not saved when SnipPro ended without being asked to.</summary>
    void Recover(List<(PaintDocument Work, Reel? Reel, string Folder)> left)
    {
        bool open = Message.Ask(null, T("SnipPro was closed before your work was saved: {0}. Open it again?", left.Count), MessageBoxImage.None, T("Open"), T("Delete")) != 1;
        foreach (var (work, reel, folder) in left)
        {
            if (open && reel != null) { OpenVideo(reel, work); continue; }
            // The old note goes only when the window has made one of its own.
            if (open) OpenEditor(work).Note();
            reel?.Dispose();
            ImageActions.DeleteTemp(folder);
        }
        undecided = false;
    }

    /// <summary>The user was not asked yet, or has not answered, what to do with work from the last time.</summary>
    bool undecided;

    internal async void OpenFiles(string[] files)
    {
        foreach (string file in files)
        {
            if (Windows.OfType<EditorWindow>().FirstOrDefault(w => string.Equals(w.FilePath, file, StringComparison.OrdinalIgnoreCase)) is { } open) { BringUp(open); continue; }
            var editor = Windows.OfType<EditorWindow>().FirstOrDefault(w => w.IsUntouched) ?? new EditorWindow();
            editor.ShowEditor();
            BringUp(editor);
            await editor.OpenFile(file);
        }
    }

    /// <summary>Opens a video in an unused editor window or a new one.</summary>
    internal EditorWindow OpenVideo(Reel reel, PaintDocument? film = null)
    {
        var editor = Windows.OfType<EditorWindow>().FirstOrDefault(w => w.IsUntouched) ?? new EditorWindow();
        if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
        launcher?.Close();
        editor.ShowEditor();
        editor.Load(reel, film);
        BringUp(editor);
        return editor;
    }

    void RegisterHotkey()
    {
        ComponentDispatcher.ThreadFilterMessage += (ref MSG msg, ref bool handled) =>
        {
            if (handled || msg.message != Native.WmHotkey) return;
            handled = true;
            int id = (int)msg.wParam;
            // PrtScn comes in another way, whatever it was chosen for.
            string? action = id == SignalId ? more.Where(m => m.Value == Shortcut.PrintScreen).Select(m => m.Key).FirstOrDefault() : id >= MoreId && id - MoreId < MoreKeys.Length ? MoreKeys[id - MoreId].Name : null;
            if (Windows.OfType<ShortcutDialog>().FirstOrDefault() is { } dialog) dialog.Show(id == SignalId ? Shortcut.PrintScreen : action != null ? more[action] : hotkey!.Value);
            else if (action != null) MoreKeys.First(k => k.Name == action).Do(this);
            else Capture(SnipMode.Rectangle);
        };
        if (Native.RegisterHotKey(0, SignalId, Native.ModNoRepeat, KeyCatcher.Signal))
            keys = new KeyCatcher(Native.VkSnapshot, () => ThreadPool.QueueUserWorkItem(_ => Native.PressKey(KeyCatcher.Signal)));
        // Keys the user chose are not replaced by others, because those may be meant for another program.
        var chosen = Shortcut.Parse(Registry.GetValue(Lang.SettingsKey, "Shortcut", null) as string);
        bool TakeMain() => hotkey != null || (chosen is { } keys ? UseKeys(keys) : Shortcut.Defaults.Any(k => UseKeys(k)));
        var others = MoreKeys.Select(k => (k.Name, Keys: Shortcut.Parse(Registry.GetValue(Lang.SettingsKey, "Shortcut." + k.Name, null) as string))).Where(k => k.Keys != null).ToList();
        bool Take()
        {
            others.RemoveAll(k => more.ContainsKey(k.Name) || UseKeys(k.Keys!.Value, k.Name));
            return TakeMain() & others.Count == 0;
        }
        if (Take()) return;
        // While Windows starts, another program may have them for a moment.
        var again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        again.Tick += (_, _) =>
        {
            bool had = hotkey != null;
            bool all = Take();
            // They may have been free only for a moment.
            if (!had && hotkey != null) ShowKeys();
            if (all) again.Stop();
        };
        again.Start();
    }

    /// <summary>Tells the keys that start a snip wherever they are shown.</summary>
    void ShowKeys()
    {
        NameTray();
        foreach (var editor in Windows.OfType<EditorWindow>()) editor.ShowShortcut();
    }

    /// <summary>Switches to other keys. When they are taken, the old ones stay and the result is false.</summary>
    /// <param name="action">One of <see cref="MoreKeys"/>, or null for a new snip.</param>
    bool UseKeys(Shortcut wanted, string? action = null)
    {
        if (action != null)
        {
            int id = IdOf(action);
            bool had = more.Remove(action, out var old);
            if (had) Native.UnregisterHotKey(0, id);
            bool given = wanted.Register(id);
            if (given) more[action] = wanted; else if (had && old.Register(id)) more[action] = old;
            CatchPrintScreen();
            return given;
        }
        if (hotkey != null) Native.UnregisterHotKey(0, HotkeyId);
        bool free = wanted.Register(HotkeyId);
        if (free) hotkey = wanted; else hotkey?.Register(HotkeyId);
        CatchPrintScreen();
        return free;
    }

    static int IdOf(string action) => MoreId + Array.FindIndex(MoreKeys, k => k.Name == action);

    /// <summary>PrtScn is only kept from Windows while it starts a snip, or while the user may choose it.</summary>
    void CatchPrintScreen()
    {
        if (hotkey == Shortcut.PrintScreen || more.ContainsValue(Shortcut.PrintScreen) || Windows.OfType<ShortcutDialog>().Any()) keys?.Start(); else keys?.Stop();
    }

    /// <summary>Opens the settings, over an editor or in the middle of the screen. Keep an open draft.</summary>
    internal void ShowSettings(Window? owner = null, bool recording = false)
    {
        if (Windows.OfType<SettingsWindow>().FirstOrDefault() is { } open)
        {
            if (recording) open.ShowRecording();
            open.Show();
            open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var settings = new SettingsWindow { Owner = owner, ShowInTaskbar = owner == null, WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
        if (recording) settings.ShowRecording();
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

    /// <summary>Whether snips show the mouse pointer.</summary>
    internal static bool ShowsPointer
    {
        get => Registry.GetValue(Lang.SettingsKey, "Pointer", null) is 1;
        set => Registry.SetValue(Lang.SettingsKey, "Pointer", value ? 1 : 0);
    }

    internal static bool ShowsSelectionMagnifier
    {
        get => Registry.GetValue(Lang.SettingsKey, "SelectionMagnifier", null) is not 0;
        set => Registry.SetValue(Lang.SettingsKey, "SelectionMagnifier", value ? 1 : 0);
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

    internal static Shortcut? ShortcutFor(string action) => action == "" ? hotkey : KeysFor(action);

    /// <param name="action">One of <see cref="MoreKeys"/>, or empty for a new snip.</param>
    internal bool ChooseShortcut(Window owner, string action, Shortcut? current, out Shortcut? value)
    {
        Shortcut? picked = null;
        var dialog = new ShortcutDialog(current, key => { picked = key; return true; },
            action == "" ? null : MoreKeys.First(k => k.Name == action).Text) { Owner = owner };
        CatchPrintScreen();
        try
        {
            bool accepted = dialog.ShowDialog() == true;
            value = dialog.Removed ? null : picked;
            return accepted;
        }
        finally { CatchPrintScreen(); }
    }

    internal void ApplyShortcuts(Dictionary<string, Shortcut?> draft)
    {
        var old = draft.Keys.ToDictionary(name => name, ShortcutFor);
        void Release()
        {
            foreach (var name in draft.Keys)
            {
                if (name == "") { Native.UnregisterHotKey(0, HotkeyId); hotkey = null; }
                else if (more.Remove(name)) Native.UnregisterHotKey(0, IdOf(name));
            }
        }
        Release();
        foreach (var (name, keys) in draft)
        {
            if (keys is not Shortcut key || UseKeys(key, name == "" ? null : name)) continue;
            Release();
            foreach (var item in old)
                if (item.Value is Shortcut previous) UseKeys(previous, item.Key == "" ? null : item.Key);
            CatchPrintScreen();
            throw new InvalidOperationException(T("Windows or another program already uses {0}. Choose other keys.", Keys(key.ToString())));
        }
        foreach (var (name, keys) in draft)
            Registry.SetValue(Lang.SettingsKey, name == "" ? "Shortcut" : "Shortcut." + name, keys?.ToString() ?? "");
        CatchPrintScreen();
        ShowKeys();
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
            ("Open editor", "", () => Current.OpenEditor()), ("Bring back the last card", "", () => Current.cards?.BringBack()), ("Past snips", "", () => Current.ShowPast()),
            ("Unlock the pins", "", () => pins.ForEach(p => p.Lock(false))), ("Close all pins", "", () => pins.ForEach(p => p.Leave())),
            null,
            ("Start screen", "", () => Current.ShowStart()), ("Settings", "", () => Current.ShowSettings()), ("Exit", "", () => Current.Exit_Click()));
        MenuItem Item(int at) => (MenuItem)menu.Items[at];
        var (first, again, back, unlock, close) = (Item(0), Item(3), Item(5), Item(7), Item(8));
        Item(6).Visibility = PastSnips.On || PastSnips.All.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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

    /// <summary>Windows wants to sign out or restart. Unless SnipPro refuses, WPF closes every window then, even one whose user wants to stay with unsaved work.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        e.Cancel = e.Cancel || Windows.OfType<Window>().Any(HoldsWork);
    }

    internal static bool HoldsWork(Window window) => window is EditorWindow { HasUnsavedWork: true } or RecordingWindow;

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        if (hotkey != null) Native.UnregisterHotKey(0, HotkeyId);
        foreach (string action in more.Keys) Native.UnregisterHotKey(0, IdOf(action));
        if (keys != null) Native.UnregisterHotKey(0, SignalId);
        // The tray icon is only there in the copy that runs, not in one that just woke it.
        if (tray != null && !undecided) ImageActions.DeleteTempFiles();
        base.OnExit(e);
    }

    /// <summary>Brings up the window that is open, or else the small start screen.</summary>
    void ShowStart()
    {
        // It opens where the icon was dragged to.
        Int32Rect? icon = launcher is { IsVisible: true } ? Native.Bounds(launcher) : null;
        launcher?.Close();
        var start = Windows.OfType<EditorWindow>().FirstOrDefault(w => w.IsStart) ?? new EditorWindow(small: true);
        BringUp(start);
        if (icon is { } at) Native.Place(start, Native.Bounds(start) with { X = at.X, Y = at.Y });
        FloatingTools.Constrain(start);
    }

    internal void Collapse(EditorWindow start)
    {
        var box = Native.Bounds(start);
        if (launcher == null)
        {
            launcher = new Launcher(ShowStart);
            launcher.Closed += (_, _) => launcher = null;
        }
        launcher.Show();
        int side = (int)(54 * Native.ScaleAt(box.X, box.Y));
        Native.Place(launcher, new Int32Rect(box.X, box.Y, side, side));
        FloatingTools.Constrain(launcher);
        start.Hide();
    }

    /// <summary>Shows a picture, or a blank canvas, in an unused editor window or a new one. Work in progress is never replaced.</summary>
    internal EditorWindow OpenEditor(PaintDocument? picture = null)
    {
        var editors = Windows.OfType<EditorWindow>().ToList();
        var editor = picture == null ? editors.LastOrDefault() : editors.FirstOrDefault(w => w.IsUntouched);
        editor ??= new EditorWindow();
        // A minimized window has no size that a picture could be fitted into.
        if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
        launcher?.Close();
        editor.ShowEditor();
        if (picture != null) editor.Load(picture);
        BringUp(editor);
        return editor;
    }

    static void BringUp(EditorWindow editor)
    {
        editor.Show();
        if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
        editor.Activate();
    }

    /// <summary>Opens the past snips, or brings them to the front.</summary>
    internal void ShowPast()
    {
        var past = Windows.OfType<PastWindow>().FirstOrDefault() ?? new PastWindow();
        past.Show();
        if (past.WindowState == WindowState.Minimized) past.WindowState = WindowState.Normal;
        past.Activate();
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
    EditorWindow? OpenPicture => Windows.OfType<EditorWindow>().LastOrDefault(w => !w.IsUntouched && !w.IsVideo);

    /// <summary>Freezes the screen and opens the snipping overlay.</summary>
    /// <param name="addTo">The editor whose picture gets the snip as a new layer.</param>
    internal async void Capture(SnipMode mode, int delay = 0, bool hideEditors = false, bool record = false, EditorWindow? addTo = null, SnipGoal goal = SnipGoal.None)
    {
        if (busy || overlay != null) return;
        busy = true;
        var hidden = new List<Window>();
        try
        {
            if (delay > 0) await CountDown(delay);
            if (hideEditors)
            {
                hidden = [.. Windows.OfType<Window>().Where(w => w is EditorWindow or SettingsWindow or PastWindow && w.IsVisible && w.WindowState != WindowState.Minimized)];
                foreach (var w in hidden) w.Hide();
                // Give the desktop time to finish the closing animation, or the window is still in the shot.
                await Task.Delay(250);
            }
            var desktop = Native.VirtualScreen;
            // First of all, because it may move while the screen is grabbed.
            var pointer = ShowsPointer && !record ? Native.GrabPointer(desktop) : null;
            overlay = new OverlayWindow(Native.GrabScreen(desktop), desktop, Native.OpenWindows(), mode, canAdd: OpenPicture != null, record, adding: addTo != null, LastArea, goal, pointer);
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
        overlay.EditRequested += picture => { PastSnips.Keep(picture); OpenEditor(picture); };
        overlay.Finished += picture => { PastSnips.Keep(picture); ShowCard(picture); };
        overlay.Copied += PastSnips.SaveCopy;
        overlay.PinRequested += (picture, place) => { PastSnips.Keep(picture); Pin(picture, place); };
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
        overlay.DelayRequested += (m, seconds) => Capture(m, seconds, hideEditors, record, addTo, goal);
        overlay.RecordRequested += (area, limit) =>
        {
            if (Windows.OfType<RecordingWindow>().Any()) { ShowAgain(); return; }
            var recording = new RecordingWindow(area, limit);
            recording.Closed += (_, _) => ShowAgain();
            recording.Finished += reel => OpenVideo(reel);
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

using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Rect = System.Windows.Rect;

namespace SnipPro;

static class Program
{
    [STAThread]
    static int Main(string[] args) => Build().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false })
        // Tips and menus are drawn inside the window, so the one that covers the screen can't hide them.
        .With(new AvaloniaNativePlatformOptions { OverlayPopups = true });
}

/// <summary>Menu bar icon, hotkey and the flow from the screen to the editor.</summary>
sealed class App : Application
{
    internal readonly List<Overlay> overlays = [];
    readonly List<Editor> editors = [];
    /// <summary>Editors that are out of the way until the snip is done.</summary>
    List<Editor> hidden = [];
    bool busy;
    Launcher? launcher;
    Settings? settings;
    Window? card, past;
    bool restoreBar, bound;
    TrayIcon? icon;
    (Rect Display, Rect Area, double Scale)? lastArea;
    void Shortcut(int action)
    {
        switch (action)
        {
            case 0: Capture(SnipMode.Window); break;
            case 1: Capture(SnipMode.Screen); break;
            case 2: Capture(SnipMode.Rectangle, reuse:true); break;
            case 3: Capture(SnipMode.Rectangle, extract:false); break;
            case 4: Capture(SnipMode.Rectangle, extract:true); break;
            default: Capture(Preferences.Current.Mode); break;
        }
    }

    public override void Initialize()
    {
        Name = "SnipPro";
        var theme = new FluentTheme();
        theme.Palettes[Avalonia.Styling.ThemeVariant.Light] = new ColorPaletteResources { Accent = Avalonia.Media.Color.Parse("#6462F0") };
        theme.Palettes[Avalonia.Styling.ThemeVariant.Dark] = new ColorPaletteResources { Accent = Avalonia.Media.Color.Parse("#6462F0") };
        Styles.Add(theme);
        // Without one, the menu of the app offers to tell about Avalonia.
        NativeMenu.SetMenu(this, []);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Lang.Use(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        if (OperatingSystem.IsMacOS() && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            // A failure must never leave the overlay stuck on top of everything.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                CloseOverlays();
                _ = Message.Ask(null, T("Something went wrong: {0}", e.Exception.Message), T("OK"));
            };
            Preferences.Current = Preferences.Load();
            Lang.Use(Preferences.Current.Locale);
            bound = Mac.Hotkey(action => Dispatcher.UIThread.Post(() => Shortcut(action)));
            CreateTray(bound);
            Dispatcher.UIThread.Post(() =>
            {
                ShowBar();
                History.Clean();
            });
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation) activation.Activated += (_, e) =>
            {
                if (e is FileActivatedEventArgs files) foreach (var file in files.Files) if (file.TryGetLocalPath() is { } path) OpenFile(path);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    void CreateTray(bool hotkey)
    {
        var menu = new NativeMenu();
        void Item(string text, Action click)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => click();
            menu.Add(item);
        }
        // The menu needs a moment to fade out, or it is still in the shot.
        Item(hotkey ? $"{T("New snip")}  {Preferences.Current.Shortcut}" : T("New snip"),
            () => DispatcherTimer.RunOnce(() => Capture(Preferences.Current.Mode), TimeSpan.FromMilliseconds(300)));
        for (int i=0; i<Preferences.Actions.Length; i++)
        {
            int action = i;
            char key = Preferences.Current.OtherKeys[i];
            Item(T(Preferences.Actions[i]) + (hotkey && key != '-' ? $"  ⇧⌘{key}" : ""),
                () => DispatcherTimer.RunOnce(() => Shortcut(action),TimeSpan.FromMilliseconds(300)));
        }
        Item(T("Open editor"), () => { if (editors.LastOrDefault() is { } open) open.Activate(); else Open(PaintDocument.Blank(1200, 800)); });
        Item("SnipPro", ShowBar);
        Item(T("Past snips"), ShowPast);
        Item(T("Settings"), () => Configure(0));
        menu.Add(new NativeMenuItemSeparator());
        Item(T("Exit"), Exit);
        if (icon != null) { icon.Menu = menu; return; }
        var tray = icon = new TrayIcon { Icon = MenuBarIcon(), ToolTipText = "SnipPro", Menu = menu };
        MacOSProperties.SetIsTemplateIcon(tray, true);
        TrayIcon.SetIcons(this, [tray]);
    }

    void ShowBar()
    {
        if (launcher == null)
        {
            launcher = new Launcher(() => Capture(Preferences.Current.Mode, true), () => Open(PaintDocument.Blank(1200,800)), Configure);
            launcher.ChoicesChanged += UpdateChoices;
            launcher.Closed += (_, _) => launcher = null;
        }
        if (!launcher.IsVisible) launcher.Show();
    }

    void UpdateChoices()
    {
        launcher?.Refresh();
        foreach (var editor in editors) editor.RefreshChoices();
    }

    internal void Configure(int page)
    {
        if (settings != null) { settings.ShowPage(page); settings.Activate(); return; }
        bool bringBack = launcher?.IsVisible == true;
        launcher?.Hide();
        settings = new Settings(p =>
        {
            var old = Preferences.Current;
            if (old.Shortcut != p.Shortcut || old.OtherKeys != p.OtherKeys)
            {
                if (!Mac.Bind(p)) throw new InvalidOperationException($"{T("Change shortcut")} — {p.Shortcut}");
                bound = true;
            }
            try { p.Save(); }
            catch { bound = Mac.Bind(old); throw; }
            if (old.Language != p.Language)
            {
                Lang.Use(p.Locale);
                bool visible = launcher?.IsVisible == true;
                launcher?.Close();
                launcher = null;
                if (visible) ShowBar();
            }
            CreateTray(bound);
            foreach (var editor in editors) editor.Board.InvalidateVisual();
        }, page);
        settings.Closed += (_, _) =>
        {
            settings = null;
            if (bringBack)
            {
                if (busy || overlays.Count != 0) restoreBar = true;
                else ShowBar();
            }
        };
        settings.Show();
        settings.Activate();
    }

    void ShowPast()
    {
        past?.Close();
        History.Clean();
        var list = new StackPanel { Spacing = 6, Margin = new(14) };
        past = new Window { Title = T("Past snips"), Width = 420, Height = 480, FlowDirection = Flow, Content = new ScrollViewer { Content = list } };
        foreach (var file in History.Files)
        {
            var b = Settings.ActionButton(file.LastWriteTime.ToString("G"), () => { OpenFile(file.FullName); past?.Close(); });
            b.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            list.Children.Add(b);
        }
        if (list.Children.Count == 0) list.Children.Add(Settings.ActionButton("Keep past snips", () => Configure(2)));
        past.Closed += (_, _) => past = null;
        past.Show();
    }

    async void Completed(PaintDocument picture, bool copied)
    {
        try { History.Keep(picture, copied); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        { await Message.Ask(null, $"{T("Could not save the picture.")}\n{e.Message}", T("OK")); }
        if (!Preferences.Current.Cards) return;
        card?.Close();
        var preview = new SnipCard(picture, () => Open(picture));
        card = preview;
        preview.Closed += (_, _) => { if (card == preview) card = null; };
        preview.Show();
    }

    /// <summary>A black drawing that macOS colours to suit the menu bar.</summary>
    static WindowIcon MenuBarIcon()
    {
        var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new(40, 40), new(192, 192));
        using (var dc = image.CreateDrawingContext()) dc.DrawGeometry(null, new ImmutablePen(Avalonia.Media.Brushes.Black.ToImmutable(), 1.8), Ui.Icon("area"));
        return new WindowIcon(image);
    }

    // ---- Snips -------------------------------------------------------------------------------------------------

    /// <summary>Freezes every display and opens the overlays.</summary>
    internal async void Capture(SnipMode mode, bool hideEditors = false, Editor? addTo = null, bool reuse = false, bool? extract = null, Board? sample = null)
    {
        if (busy || overlays.Count > 0) return;
        busy = true;
        try
        {
            restoreBar = launcher?.IsVisible == true;
            launcher?.Hide();
            card?.Close();
            if (!hideEditors && restoreBar) await Task.Delay(200);
            if (hideEditors)
            {
                hidden = [.. editors.Where(w => w.IsVisible && w.WindowState != WindowState.Minimized)];
                foreach (var editor in hidden) editor.Hide();
                // They need a moment to fade out, or they are still in the shot.
                await Task.Delay(250);
            }
            if (Preferences.Current.Delay > 0) await Task.Delay(TimeSpan.FromSeconds(Preferences.Current.Delay));
            if (!Mac.MayCapture)
            {
                Mac.AskToCapture();
                if (await Message.Ask(null, T("macOS does not let SnipPro see the screen yet. Switch SnipPro on in System Settings under screen recording, then start it again."), T("Open System Settings"), T("Cancel")) == 0) Mac.OpenCaptureSettings();
                return;
            }
            var pointer = Mac.Pointer;
            var windows = Mac.Windows();
            var displays = Mac.Displays();
            var pictures = await Task.WhenAll(displays.Select(Mac.Grab));
            // The one under the pointer comes last, so it gets the keys.
            foreach (var (display, picture) in displays.Zip(pictures).OrderBy(d => reuse && lastArea != null ? d.First == lastArea.Value.Display : d.First.Contains(pointer)))
            {
                Show(display, picture, windows, mode, addTo, pointer);
                var overlay = overlays[^1];
                overlay.ExtractOnEnter = extract;
                if (sample != null) overlay.PickColor(sample);
                if (reuse && lastArea is { } last && last.Display == display && last.Scale == picture.PixelWidth / display.Width)
                    overlay.Select(last.Area);
            }
            if (mode == SnipMode.Screen) overlays[^1].SelectAll();
        }
        catch { CloseOverlays(); throw; }
        finally
        {
            busy = false;
            if (overlays.Count == 0) ShowEditors();
        }
    }

    internal void Show(Rect display, BitmapSource picture, List<Rect> windows, SnipMode mode, Editor? addTo = null, System.Windows.Point? pointer = null)
    {
        double scale = picture.PixelWidth / display.Width;
        var overlay = new Overlay(picture, display.Size, [.. windows.Select(w => new Rect(Math.Round((w.X - display.X) * scale), Math.Round((w.Y - display.Y) * scale), Math.Round(w.Width * scale), Math.Round(w.Height * scale)))], mode);
        overlays.Add(overlay);
        overlay.Closed += (_, _) => { overlays.Remove(overlay); CloseOverlays(); if (overlays.Count == 0) ShowEditors(); };
        overlay.Started += () => { foreach (var other in overlays) if (other != overlay) other.Clear(); };
        overlay.ModeChanged += value => { foreach (var other in overlays) if (other != overlay) other.SetMode(value, tell: false); };
        overlay.Paused += paused => { foreach (var each in overlays) Mac.Raise(each, !paused); };
        if (addTo == null) overlay.EditRequested += snip => Open(snip);
        overlay.Completed += (snip, copied) =>
        {
            lastArea = (display,overlay.SelectedArea,scale);
            if (addTo != null && editors.Contains(addTo))
            {
                addTo.Board.Add(Mark.Picture(snip.Flatten(), default), true);
                addTo.Activate();
            }
            Completed(snip, copied);
        };
        if (Preferences.Current.Pointer && pointer is { } p && display.Contains(p))
            overlay.PointerAt = new((p.X - display.X) * scale, (p.Y - display.Y) * scale);
        overlay.Opened += (_, _) => Mac.Cover(overlay, display);
        overlay.Show();
    }

    void ShowEditors()
    {
        if (restoreBar) { restoreBar = false; ShowBar(); }
        foreach (var editor in hidden) editor.Show();
        hidden = [];
    }

    void CloseOverlays() { foreach (var overlay in overlays.ToList()) overlay.Close(); }

    // ---- Editors -----------------------------------------------------------------------------------------------

    Editor Open(PaintDocument picture, string? path = null)
    {
        var editor = new Editor(picture, path);
        editors.Add(editor);
        editor.SnipRequested += () => Capture(Preferences.Current.Mode, hideEditors: true);
        editor.Configure += Configure;
        editor.Board.ScreenColorRequested += () => Capture(SnipMode.Rectangle,true,sample:editor.Board);
        editor.ChoicesChanged += UpdateChoices;
        editor.AddRequested += () => Capture(Preferences.Current.Mode, true, editor);
        editor.NewRequested += () => Open(PaintDocument.Blank(1200,800));
        editor.PastRequested += ShowPast;
        editor.Closed += (_, _) => { editors.Remove(editor); if (editors.Count == 0) Mac.ShowInDock(false); };
        Mac.ShowInDock(true);
        editor.Show();
        editor.Activate();
        return editor;
    }

    async void OpenFile(string path)
    {
        try { Open(Editor.Read(path), path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException) { await Message.Ask(null, $"{T("Could not open this file as a picture.")}\n\n{e.Message}", T("OK")); }
    }

    /// <summary>Each editor may still ask about unsaved work, and Cancel there stops the exit.</summary>
    async void Exit()
    {
        foreach (var editor in editors.ToList())
        {
            editor.Activate();
            if (!await editor.TryClose()) return;
        }
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}

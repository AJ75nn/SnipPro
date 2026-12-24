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

    public override void Initialize()
    {
        Name = "SnipPro";
        Styles.Add(new FluentTheme());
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
            bool hotkey = Mac.Hotkey(() => Dispatcher.UIThread.Post(() => Capture(SnipMode.Rectangle)));
            CreateTray(hotkey);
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
        void Snip(string text, SnipMode mode) => Item(text, () => DispatcherTimer.RunOnce(() => Capture(mode), TimeSpan.FromMilliseconds(300)));
        Snip(hotkey ? $"{T("New snip")}  {Keys("Ctrl+Shift+2")}" : T("New snip"), SnipMode.Rectangle);
        Snip(T("Snip a window"), SnipMode.Window);
        Snip(T("Snip the full screen"), SnipMode.Screen);
        Item(T("Open editor"), () => { if (editors.LastOrDefault() is { } open) open.Activate(); else Open(PaintDocument.Blank(1200, 800)); });
        menu.Add(new NativeMenuItemSeparator());
        Item(T("Exit"), Exit);
        var tray = new TrayIcon { Icon = MenuBarIcon(), ToolTipText = "SnipPro", Menu = menu };
        MacOSProperties.SetIsTemplateIcon(tray, true);
        TrayIcon.SetIcons(this, [tray]);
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
    internal async void Capture(SnipMode mode, bool hideEditors = false)
    {
        if (busy || overlays.Count > 0) return;
        busy = true;
        try
        {
            if (hideEditors)
            {
                hidden = [.. editors.Where(w => w.IsVisible && w.WindowState != WindowState.Minimized)];
                foreach (var editor in hidden) editor.Hide();
                // They need a moment to fade out, or they are still in the shot.
                await Task.Delay(250);
            }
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
            foreach (var (display, picture) in displays.Zip(pictures).OrderBy(d => d.First.Contains(pointer))) Show(display, picture, windows, mode);
            if (mode == SnipMode.Screen) overlays[^1].SelectAll();
        }
        catch { CloseOverlays(); throw; }
        finally
        {
            busy = false;
            if (overlays.Count == 0) ShowEditors();
        }
    }

    internal void Show(Rect display, BitmapSource picture, List<Rect> windows, SnipMode mode)
    {
        double scale = picture.PixelWidth / display.Width;
        var overlay = new Overlay(picture, display.Size, [.. windows.Select(w => new Rect(Math.Round((w.X - display.X) * scale), Math.Round((w.Y - display.Y) * scale), Math.Round(w.Width * scale), Math.Round(w.Height * scale)))], mode);
        overlays.Add(overlay);
        overlay.Closed += (_, _) => { overlays.Remove(overlay); CloseOverlays(); if (overlays.Count == 0) ShowEditors(); };
        overlay.Started += () => { foreach (var other in overlays) if (other != overlay) other.Clear(); };
        overlay.ModeChanged += value => { foreach (var other in overlays) if (other != overlay) other.SetMode(value, tell: false); };
        overlay.Paused += paused => { foreach (var each in overlays) Mac.Raise(each, !paused); };
        overlay.EditRequested += snip => Open(snip);
        overlay.Opened += (_, _) => Mac.Cover(overlay, display);
        overlay.Show();
    }

    void ShowEditors()
    {
        foreach (var editor in hidden) editor.Show();
        hidden = [];
    }

    void CloseOverlays() { foreach (var overlay in overlays.ToList()) overlay.Close(); }

    // ---- Editors -----------------------------------------------------------------------------------------------

    Editor Open(PaintDocument picture, string? path = null)
    {
        var editor = new Editor(picture, path);
        editors.Add(editor);
        editor.SnipRequested += () => Capture(SnipMode.Rectangle, hideEditors: true);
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

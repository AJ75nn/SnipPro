using System.Diagnostics;
using System.Windows.Media.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SnipPro;

static partial class Tests
{
    /// <summary>Runs the real app on a Mac and looks at what macOS makes of it. The pictures show whether the overlay covers the menu bar and the Dock.</summary>
    public static int Live(string folder)
    {
        Directory.CreateDirectory(folder);
        Preferences.Folder = Path.Combine(Path.GetTempPath(), $"SnipPro-live-{Guid.NewGuid():N}");
        return SnipPro.Program.Build().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
        {
            try { await TryEverything((App)Application.Current!, folder); }
            catch (Exception e) { failures++; Console.WriteLine($"FAILED: {e}"); }
            Console.WriteLine($"{checks} checks on a Mac, {failures} failed");
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life) life.Shutdown(failures == 0 ? 0 : 1);
        })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
    }

    static async Task TryEverything(App app, string folder)
    {
        await Task.Delay(1000);
        if (app.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) throw new InvalidOperationException("Desktop lifetime required");
        var bar = desktop.Windows.OfType<Launcher>().Single();
        Check(bar.IsVisible && bar.Bounds.Width >= 50, "the floating launcher opens");
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder, "launcher.png"));
        app.Configure(2);
        var prefs = desktop.Windows.OfType<Settings>().Single();
        await Task.Delay(500);
        Check(prefs.IsVisible && prefs.Pages[2].Bounds.Width > 0, "the snip settings are visible");
        Check(!bar.IsVisible, "the launcher cannot cover settings");
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder, "settings.png"));
        prefs.ShowPage(4);
        await Task.Delay(300);
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder, "video-settings.png"));
        prefs.Close();
        Check(bar.IsVisible, "the launcher returns after settings");
        Check(Mac.Bind(Preferences.Current with { Control = true, Key = "9", OtherKeys = "8----" }), "register a different shortcut");
        Check(!Mac.Bind(Preferences.Current with { OtherKeys = "2----" }), "duplicate shortcuts are rejected");
        Check(Mac.Bind(Preferences.Current), "restore the capture shortcut");
        var displays = Mac.Displays();
        Console.WriteLine($"displays {string.Join(" | ", displays)}, pointer {Mac.Pointer}, windows {string.Join(" | ", Mac.Windows())}");
        Check(displays.Length > 0 && displays[0] is { X: 0, Y: 0, Width: > 0, Height: > 0 }, "the main display is the first and starts at 0,0");
        Check(displays.Any(d => d.Contains(Mac.Pointer)), "the pointer is on a display");

        bool allowed = Mac.MayCapture;
        Console.WriteLine(allowed ? "may capture the screen" : "NOTE: may not capture the screen, so a made-up picture is used");
        foreach (var display in displays)
        {
            var clock = Stopwatch.StartNew();
            BitmapSource picture = allowed ? await Mac.Grab(display) : Desktop((int)display.Width, (int)display.Height);
            double scale = picture.PixelWidth / display.Width;
            Console.WriteLine($"{display}: {picture.PixelWidth} × {picture.PixelHeight}, {scale} pixels per point, after {clock.ElapsedMilliseconds} ms");
            Check(scale >= 1 && Math.Abs(picture.PixelHeight - display.Height * scale) < 1, "the picture has the shape of the display");
            app.Show(display, picture, Mac.Windows(), SnipMode.Rectangle);
        }
        await Task.Delay(2000);
        Same(app.overlays.Count, displays.Length, "one overlay for each display");
        foreach (var (overlay, display) in app.overlays.Zip(displays)) Check(Math.Abs(overlay.ClientSize.Width - display.Width) < 1 && Math.Abs(overlay.ClientSize.Height - display.Height) < 1, $"the overlay is as large as the display: {overlay.ClientSize}");
        Check(app.overlays[^1].IsActive, "the overlay gets the keys");
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder, "overlay.png"));
        app.overlays[0].SelectAll();
        await Task.Delay(500);
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder, "selected.png"));

        await ImageActions.Copy(app.overlays[0], Desktop(20, 10));
        string clipboard = await Run("/usr/bin/osascript", "-e", "clipboard info");
        Check(clipboard.Contains("PNG"), $"a picture is on the clipboard: {clipboard}");
        app.overlays[0].Close();
        await Task.Delay(500);
        Same(app.overlays.Count, 0, "closing one closes all");

        // Pressing keys for the user needs a permission that a build machine may not have.
        Console.WriteLine($"pressing the keys: {await Run("/usr/bin/osascript", "-e", "tell application \"System Events\" to key code 19 using {command down, shift down}")}");
        await Task.Delay(3000);
        Console.WriteLine(app.overlays.Count > 0 ? "the hotkey works" : "NOTE: the hotkey could not be tried here");
        if (allowed && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Check(app.overlays.Count > 0, "the registered shortcut starts capture");
        if (app.overlays.Count > 0) Check(!bar.IsVisible, "launcher stays out of the screenshot");
        foreach (var overlay in app.overlays.ToList()) overlay.Close();
        Check(bar.IsVisible, "launcher returns after capture");
        var sample = PaintDocument.Blank(580,140);
        sample.Add(new Mark { Tool = Tool.Text, Text = "TEST DOCUMENT", Color = System.Windows.Media.Colors.Black,
            Font = new TextStyle("Arial",48), Points = [new(20,30)] });
        var pin = PictureActions.Pin(sample.Flatten());
        Check(pin.IsVisible && pin.Topmost,"pin a picture");
        pin.Close();
        var editor = new Editor(sample) { Width = 970, Height = 620 };
        sample.MarkSaved();
        editor.Show();
        await Task.Delay(500);
        await Run("/usr/sbin/screencapture", "-x", Path.Combine(folder,"editor.png"));
        editor.Close();
        var recognized = await PictureActions.Recognize(Imaging.OnWhite(sample.Flatten()));
        Check(recognized.Contains("TEST",StringComparison.OrdinalIgnoreCase),$"Vision reads test text: {recognized}");
    }

    static async Task<string> Run(string tool, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo(tool, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        // Never blocks: macOS may ask this app for the clipboard while the tool waits.
        using var patience = new CancellationTokenSource(20_000);
        try { await process.WaitForExitAsync(patience.Token); }
        catch (OperationCanceledException) { process.Kill(); return "no answer"; }
        return (await output + await error).Trim();
    }
}

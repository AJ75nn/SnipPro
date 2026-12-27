using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>
/// Snips that were taken before, each with everything drawn on it still editable. Nothing is kept until the user switches it on, because snips often show private things.
/// </summary>
static class PastSnips
{
    /// <summary>What is older goes, and so does the oldest when all of them take more space than this.</summary>
    const int Days = 30;
    internal static long MostBytes = 500L << 20;
    const int SmallSide = 360;

    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipPro", "Past snips");

    public static bool On
    {
        get => Registry.GetValue(Lang.SettingsKey, "PastSnips", null) is 1;
        set => Registry.SetValue(Lang.SettingsKey, "PastSnips", value ? 1 : 0);
    }

    /// <summary>A folder in which every copied snip is also saved as a PNG, or null.</summary>
    public static string? CopiesFolder
    {
        get => Registry.GetValue(Lang.SettingsKey, "CopiesFolder", null) as string is { Length: > 0 } folder ? folder : null;
        set => Registry.SetValue(Lang.SettingsKey, "CopiesFolder", value ?? "");
    }

    static Task writing = Task.CompletedTask;

    /// <summary>Keeps a finished snip, in the background.</summary>
    public static void Keep(PaintDocument picture)
    {
        if (!On) return;
        // What the user has covered is not kept, so nobody can uncover it later.
        var copy = new PaintDocument(picture.Width, picture.Height, picture.Layers);
        copy.MakePermanent();
        var small = Small(copy.Flatten());
        string name = DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        // One after the other, so that tidying up never meets a half written file.
        writing = writing.ContinueWith(_ =>
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = FreePath(Folder, name, ".snippro");
                ProjectFile.Save(copy, path);
                File.WriteAllBytes(Path.ChangeExtension(path, ".png"), ImageActions.Png(small));
                Tidy();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }, TaskScheduler.Default);
    }

    /// <summary>Saves a copied snip to the folder the user chose for that. Not being able to must not get in the way of copying.</summary>
    public static void SaveCopy(PaintDocument picture)
    {
        if (CopiesFolder is not { } folder) return;
        var png = ImageActions.Png(picture.Flatten());
        string name = ImageActions.DefaultName();
        Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(FreePath(folder, name, ".png"), png);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        });
    }

    static string FreePath(string folder, string name, string ending)
    {
        for (int i = 1; ; i++)
            if (Path.Combine(folder, i == 1 ? name + ending : $"{name} ({i}){ending}") is var path && !File.Exists(path)) return path;
    }

    static BitmapSource Small(BitmapSource image)
    {
        double scale = (double)SmallSide / Math.Max(image.PixelWidth, image.PixelHeight);
        return scale >= 1 ? image : Imaging.Scale(image, Math.Max(1, (int)(image.PixelWidth * scale)), Math.Max(1, (int)(image.PixelHeight * scale)));
    }

    /// <summary>The snips, newest first.</summary>
    public static IReadOnlyList<string> All => Directory.Exists(Folder) ? [.. new DirectoryInfo(Folder).GetFiles("*.snippro").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name).Select(f => f.FullName)] : [];

    internal static void Tidy()
    {
        long bytes = 0;
        foreach (string path in All)
        {
            var file = new FileInfo(path);
            bytes += file.Length;
            if (bytes > MostBytes || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-Days)) Delete(path);
        }
    }

    public static void Delete(string path)
    {
        foreach (string file in new[] { path, Path.ChangeExtension(path, ".png") })
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void DeleteAll()
    {
        writing.Wait();
        foreach (string path in All) Delete(path);
    }

    /// <summary>For the self-check, which can't go on before a snip is there.</summary>
    internal static void Finish() => writing.Wait();
}

/// <summary>Shows the past snips. A click opens one in the editor.</summary>
sealed class PastWindow : Window
{
    readonly WrapPanel all = new() { Margin = new Thickness(12) };
    readonly TextBlock nothing = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap };

    public PastWindow()
    {
        (Width, Height, MinWidth, MinHeight) = (860, 620, 300, 300);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetBinding(TitleProperty, Bind("Past snips"));
        nothing.SetBinding(TextBlock.TextProperty, Bind("There are no past snips yet."));
        nothing.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var grid = new Grid { Children = { new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, nothing } };
        grid.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(Lang.Flow)) { Source = Lang.Current });
        Content = grid;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        // Others may have come meanwhile.
        Activated += (_, _) => Fill();
        Fill();
    }

    void Fill()
    {
        var paths = PastSnips.All;
        if (paths.SequenceEqual(all.Children.OfType<Button>().Select(b => (string)b.Tag))) { ShowNothing(); return; }
        all.Children.Clear();
        foreach (string path in paths) all.Children.Add(Tile(path));
        ShowNothing();
        void ShowNothing() => nothing.Visibility = all.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    Button Tile(string path)
    {
        var picture = new Image { Height = 130, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, FlowDirection = FlowDirection.LeftToRight };
        try { picture.Source = Imaging.Load(Path.ChangeExtension(path, ".png")); }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { }
        string when = Ltr(File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        var button = new Button
        {
            Tag = path, Width = 190, Margin = new Thickness(6), Padding = new Thickness(8),
            Content = new StackPanel { Children = { picture, new TextBlock { Text = when, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) } } },
        };
        AutomationProperties.SetName(button, when);
        button.Click += (_, _) => Open(path);
        button.ContextMenu = SnipCard.MakeMenu(("Open in editor", "", () => Open(path)), ("Copy", "", () => { if (Load(path) is { } snip) ImageActions.Copy(snip.Flatten()); }), ("Delete", "Del", () => Remove(path)));
        button.KeyDown += (_, e) => { if (e.Key == Key.Delete) Remove(path); };
        return button;
    }

    PaintDocument? Load(string path)
    {
        try { return ProjectFile.Load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Message.Show($"{T("Could not open this file as a picture.")}\n\n{e.Message}", MessageBoxImage.Error, this);
            return null;
        }
    }

    void Open(string path)
    {
        if (Load(path) is { } snip) App.Current.OpenEditor(snip);
    }

    void Remove(string path)
    {
        PastSnips.Delete(path);
        Fill();
    }
}

using System.Windows.Media;
using System.Windows.Media.Imaging;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Path = Avalonia.Controls.Shapes.Path;

namespace SnipPro;

/// <summary>Buttons and bars that the overlay and the editor have in common.</summary>
static class Ui
{
    // The same drawings as on the website, in a field of 20 × 20.
    static readonly Dictionary<string, string> Icons = new()
    {
        ["mark"] = "M2,6 V2 H6 M18,14 V18 H14 M6,18 H2 V14 M16,2 L18,4 L10,12 L6,14 L8,10 Z",
        ["add"] = "M10,3 V17 M3,10 H17",
        ["LeftLines"] = "M1,0 V16 M4,3 H14 V7 H4 Z M4,10 H10 V14 H4 Z",
        ["CenterLines"] = "M8,0 V16 M2,3 H14 V7 H2 Z M4,10 H12 V14 H4 Z",
        ["RightLines"] = "M15,0 V16 M2,3 H12 V7 H2 Z M6,10 H12 V14 H6 Z",
        ["TopLines"] = "M0,1 H16 M3,4 V14 H7 V4 Z M10,4 V10 H14 V4 Z",
        ["MiddleLines"] = "M0,8 H16 M3,2 V14 H7 V2 Z M10,4 V12 H14 V4 Z",
        ["BottomLines"] = "M0,15 H16 M3,2 V12 H7 V2 Z M10,6 V12 H14 V6 Z",
        ["SpreadXLines"] = "M1,0 V16 M15,0 V16 M6,3 H10 V13 H6 Z",
        ["SpreadYLines"] = "M0,1 H16 M0,15 H16 M3,6 V10 H13 V6 Z",
        ["cut"] = "M3,3 L15,14 M17,3 L5,14 M2,15 A3,3 0 1 0 8,15 A3,3 0 1 0 2,15 M12,15 A3,3 0 1 0 18,15 A3,3 0 1 0 12,15",
        ["paste"] = "M6,4 H3 V18 H17 V4 H14 M7,2 H13 V6 H7 Z M7,10 H13 M7,14 H12",
        ["select"] = "M2,7 V3 H6 M9,3 H11 M14,3 H18 V7 M18,10 V11 M18,14 V17 H14 M11,17 H9 M6,17 H2 V14 M2,11 V10",
        ["pencil"] = "M3,13 L14,2 L18,6 L7,17 L2,18 Z M11,5 L15,9 M3,13 L7,17",
        ["nib"] = "M2,18 L5,7 L13,4 L16,7 L13,15 Z M2,18 L8,12 M12,3 L17,8 M8,11 A1,1 0 1 0 10,11 A1,1 0 1 0 8,11",
        ["spray"] = "M3,9 H11 V18 H3 Z M5,9 V5 H9 V9 M12,5 H13 M16,3 H17 M16,7 H17 M18,5 H19",
        ["eraser"] = "M2,12 L12,2 L18,8 L9,17 H7 Z M6,8 L12,14 M8,17 H18",
        ["fill"] = "M2,10 L10,2 L17,9 L9,17 Z M4,8 H16 M5,2 L10,7 M17,13 Q13,18 17,18 Q20,18 17,13",
        ["dropper"] = "M3,14 L11,6 L14,9 L6,17 L2,18 Z M9,4 L16,11 M12,6 L16,2 L18,4 L14,8",
        ["shapes"] = "M2,2 H11 V11 H2 Z M13,8 A5,5 0 1 1 8,13",
        ["cover"] = "M2,6 H18 V14 H2 Z M3,10 H17 M3,8 H17 M3,12 H17",
        ["focus"] = "M7,2 H2 V7 M13,2 H18 V7 M18,13 V18 H13 M2,13 V18 H7 M6,10 A4,4 0 1 0 14,10 A4,4 0 1 0 6,10",
        ["crop"] = "M5,2 V15 H18 M2,5 H15 V18 M8,12 L18,2",
        ["resize"] = "M3,10 V17 H10 M10,3 H17 V10 M3,17 L17,3",
        ["rotate"] = "M3,9 A7,7 0 1 1 6,16 M3,3 V9 H9",
        ["zoom"] = "M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8 M12,12 L18,18 M5,8 H11 M8,5 V11",
        ["minus"] = "M3,10 H17",
        ["type"] = "M2,15 L7,3 L12,15 M4,11 H10 M13,10 Q18,7 18,12 V16 M18,12 Q12,12 13,15 Q14,17 18,15",
        ["new"] = "M4,2 H12 L16,6 V18 H4 Z M12,2 V6 H16",
        ["layers"] = "M2,6 L10,2 L18,6 L10,10 Z M2,10 L10,14 L18,10 M2,14 L10,18 L18,14",
        ["up"] = "M4,13 L10,7 L16,13",
        ["down"] = "M4,7 L10,13 L16,7",
        ["lock"] = "M4,9 H16 V18 H4 Z M6,9 V6 A4,4 0 0 1 14,6 V9",
        ["camera"] = "M2,6 H6 L8,3 H12 L14,6 H18 V17 H2 Z M7,11 A3,3 0 1 0 13,11 A3,3 0 1 0 7,11",
        ["video"] = "M2,5 H12 V15 H2 Z M12,9 L18,5 V15 L12,11",
        ["delay"] = "M10,2 A8,8 0 1 0 10,18 A8,8 0 1 0 10,2 M10,5 V10 L14,12",
        ["settings"] = "M2,5 H6 M10,5 H18 M2,15 H10 M14,15 H18 M8,3 A2,2 0 1 0 8,7 A2,2 0 1 0 8,3 M12,13 A2,2 0 1 0 12,17 A2,2 0 1 0 12,13",
        ["pin"] = "M6,3 H14 L13,10 L16,13 H4 L7,10 Z M10,13 V18",
        ["history"] = "M2,3 V8 H7 M2,8 A8,8 0 1 1 3,14 M10,6 V10 L14,12",
        ["pointer"] = "M4,2.5 L16,10 L10.6,11.2 L8,16.5 Z",
        ["brush"] = "M17,3 L9.5,11 M9.5,11 C7.5,10 5,11.5 5,13.5 C5,15.5 4,16.5 2.5,17 C5.5,17.8 10,17 10.5,13.5 C10.6,12.5 10.2,11.6 9.5,11 Z",
        ["line"] = "M3,17 L17,3",
        ["arrow"] = "M3,17 L17,3 M8,3 H17 V12",
        ["rectangle"] = "M2.5,4.5 H17.5 V15.5 H2.5 Z",
        ["marker"] = "M6,3 V8 L8,11 V17 L12,15 V11 L14,8 V3 M6,8 H14",
        ["text"] = "M4,17 L9.6,3 H10.4 L16,17 M6.2,12 H13.8 M2.5,17 H5.9 M14.1,17 H17.5",
        ["dot"] = "M2.5,10 A7.5,7.5 0 1 0 17.5,10 A7.5,7.5 0 1 0 2.5,10 Z M8.3,8 L10.3,6.5 V13.5",
        ["undo"] = "M4,3 V8 H9 M4.5,8 C7,4 13,3.5 15.5,7.5 C18,11.5 14,16 9,17",
        ["redo"] = "M16,3 V8 H11 M15.5,8 C13,4 7,3.5 4.5,7.5 C2,11.5 6,16 11,17",
        ["open"] = "M11,3 H17 V9 M17,3 L9,11 M8,4 H3.5 V16.5 H16 V12",
        ["copy"] = "M7,3 H16 V14 H7 Z M7,6 H4 V17 H13 V14",
        ["save"] = "M3,3 H14 L17,6 V17 H3 Z M6,3 V7 H13 V3 M6,17 V11 H14 V17",
        ["close"] = "M4,4 L16,16 M16,4 L4,16",
        ["window"] = "M2.5,3.5 H17.5 V16.5 H2.5 Z M2.5,7 H17.5",
        ["screen"] = "M2,3.5 H18 V14 H2 Z M7,17 H13 M10,14 V17",
        ["area"] = "M2.5,8 V4.5 H6 M8.5,4.5 H11.5 M14,4.5 H17.5 V8 M17.5,12 V15.5 H14 M11.5,15.5 H8.5 M6,15.5 H2.5 V12",
        ["free"] = "M6,16.5 C-1,11 2,3 9,2.5 C16,2 20,7 17,11.5 C14,16 11,11 9.5,14.5 C8,18 7,17.3 6,16.5 Z",
        ["folder"] = "M2,4 H8 L10,6.5 H18 V16 H2 Z",
        ["bin"] = "M3,5 H17 M7.5,5 V3 H12.5 V5 M5,5 L6,17 H14 L15,5 M8.5,8.5 V13.5 M11.5,8.5 V13.5",
    };

    public static Avalonia.Media.Geometry Icon(string name) => Avalonia.Media.Geometry.Parse(Icons[name]);

    static T Prepare<T>(T button, object content, string tip) where T : Button
    {
        (button.Width, button.Height, button.Margin, button.Padding, button.CornerRadius) = (36, 36, new(1), default, new(18));
        (button.Background, button.BorderThickness, button.Content) = (Avalonia.Media.Brushes.Transparent, default, content);
        (button.HorizontalContentAlignment, button.VerticalContentAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        // Shortcuts belong to the picture, so buttons that are clicked do not take the keys.
        button.Focusable = false;
        ToolTip.SetTip(button, tip);
        ToolTip.SetShowDelay(button, 300);
        AutomationProperties.SetName(button, tip);
        return button;
    }

    internal static Path Picture(string icon)
    {
        // Bars of right-to-left languages would mirror it.
        var path = new Path { FlowDirection = FlowDirection.LeftToRight, Data = Icon(icon), Width = 20, Height = 20, StrokeThickness = 1.5, StrokeJoin = Avalonia.Media.PenLineJoin.Round, StrokeLineCap = Avalonia.Media.PenLineCap.Round };
        path[!Shape.StrokeProperty] = path[!TextElement.ForegroundProperty];
        return path;
    }

    public static Button Button(string icon, string tip, Action click) => Button(Picture(icon), tip, click);
    public static Button Button(Control content, string tip, Action click)
    {
        var button = Prepare(new Button(), content, tip);
        button.Click += (_, _) => click();
        return button;
    }

    public static T Toggle<T>(string icon, string tip, object? tag, Action<object?> click) where T : ToggleButton, new()
    {
        var button = Prepare(new T { Tag = tag }, Picture(icon), tip);
        button.Click += (_, _) => click(button.IsChecked == true ? tag : null);
        return button;
    }

    public static Border Bar(Control content) => new()
    {
        Background = new Avalonia.Media.SolidColorBrush(0xF2242426), BorderBrush = new Avalonia.Media.SolidColorBrush(0x40FFFFFF), BorderThickness = new(1), CornerRadius = new(10), Padding = new(4),
        Cursor = System.Windows.Input.Cursors.Arrow, Child = content,
    };

    public static Border Divider() => new() { Width = 1, Margin = new(6, 8), Background = new Avalonia.Media.SolidColorBrush(0x40808080) };
}

/// <summary>Tools, colours and thickness for a <see cref="Board"/>.</summary>
sealed partial class ToolBar : UserControl
{
    static readonly (Color Color, string Name)[] QuickColors =
    [
        (Color.FromRgb(0xFF, 0x3B, 0x30), "Red"), (Color.FromRgb(0xFF, 0x95, 0x00), "Orange"), (Color.FromRgb(0xFF, 0xD6, 0x0A), "Yellow"), (Color.FromRgb(0x34, 0xC7, 0x59), "Green"),
        (Color.FromRgb(0x32, 0xAD, 0xE6), "Light blue"), (Color.FromRgb(0x2F, 0x6B, 0xFF), "Blue"), (Color.FromRgb(0xAF, 0x52, 0xDE), "Purple"), (Color.FromRgb(0xFF, 0x2D, 0x92), "Pink"),
        (Colors.Black, "Black"), (Color.FromRgb(0x8E, 0x8E, 0x93), "Gray"), (Colors.White, "White"), (Color.FromRgb(0x8B, 0x57, 0x2A), "Brown"),
    ];

    readonly Board board;
    readonly StackPanel palette = new() { MinWidth = 132, Margin = new(6), IsVisible = false, FlowDirection = Flow }, tools = new(), labels = new() { Margin = new(2, 8, 2, 0) };
    readonly Border chip = new() { Width = 18, Height = 18, CornerRadius = new(9), BorderBrush = Avalonia.Media.Brushes.Gray, BorderThickness = new(1) };
    readonly TextBlock sizeText = new() { FontSize = 12, Margin = new(2, 8, 2, 0) };
    readonly Slider slider = new() { Minimum = 1, Maximum = 40, Focusable = false };
    readonly TextBox next = new() { MaxLength = 12 };
    bool syncing;

    /// <summary>The bar has another size now.</summary>
    public event Action? Resized;

    /// <summary>The next label is being typed, so keys belong to it.</summary>
    public bool IsTyping => next.IsFocused;

    public ToolBar(Board board)
    {
        this.board = board;
        var swatches = new WrapPanel { Width = 132 };
        foreach (var (color, name) in QuickColors)
        {
            var swatch = Ui.Button(new Border { Width = 18, Height = 18, CornerRadius = new(9), BorderBrush = Avalonia.Media.Brushes.Gray, BorderThickness = new(1), Background = new SolidColorBrush(color).Native }, T(name), () => board.SetPen(color, Board.Thickness));
            (swatch.Width, swatch.Height) = (31, 31);
            swatches.Children.Add(swatch);
        }
        AutomationProperties.SetName(slider, T("Thickness"));
        AutomationProperties.SetName(next, T("Next label"));
        ToolTip.SetTip(next, T("Type any number or letter. Counting goes on from there."));
        labels.Children.Add(new TextBlock { Text = T("Next label"), FontSize = 12, Margin = new(0, 0, 0, 4) });
        labels.Children.Add(next);
        palette.Children.AddRange([swatches, sizeText, slider, labels]);
        if (board.EditorMode) AddColors();

        foreach (var (tool, icon, tip) in new (object?, string, string)[]
        {
            (null, "pointer", Tip("Pick and move elements ({0}). Double-click text to edit it", "V")), (Tool.Brush, "brush", T("Brush")), (ShapeKind.Line, "line", T("Line")), (ShapeKind.Arrow, "arrow", T("Arrow")),
            (ShapeKind.Rectangle, "rectangle", T("Rectangle")), (Tool.Highlighter, "marker", T("Highlighter")), (Tool.Text, "text", T("Text")), (Tool.Number, "dot", T("Numbered dots")),
        })
            tools.Children.Add(Ui.Toggle<ToggleButton>(icon, tip, tool, board.SetTool));
        tools.Children.Add(Ui.Button(chip, T("Color and thickness"), () => ShowPalette(!palette.IsVisible)));
        tools.Children.Add(Ui.Button("undo", Tip("Undo", "Ctrl+Z"), board.Undo));

        var strip = new StackPanel { Orientation = Orientation.Horizontal, Children = { palette, tools } };
        if (board.EditorMode) strip.Children.Add(MoreTools());
        Content = strip;
        slider.ValueChanged += (_, e) => { if (!syncing) board.SetPen(Board.Color, Math.Round(e.NewValue)); };
        next.TextChanged += (_, _) => { if (!syncing) board.Numbers.Set(next.Text ?? ""); };
        board.Changed += Sync;
        Sync();
    }

    public void ShowPalette(bool show)
    {
        palette.IsVisible = show;
        Resized?.Invoke();
    }

    void Sync()
    {
        syncing = true;
        // The pointer has no tag, so it is lit when there is no tool.
        foreach (var b in tools.Children.OfType<ToggleButton>().Concat(extra.Children.OfType<ToggleButton>())) b.IsChecked = Equals(b.Tag, board.Tool);
        chip.Background = new SolidColorBrush(Board.Color).Native;
        slider.Value = Board.Thickness;
        sizeText.Text = T("Thickness: {0}", $"{Board.Thickness:0}");
        if (!next.IsFocused) next.Text = board.Numbers.Next(board.Doc.Marks);
        bool numbers = board.Tool is Tool.Number;
        if (labels.IsVisible != numbers)
        {
            labels.IsVisible = numbers;
            // The label can be changed there, so the panel opens by itself.
            if (numbers) palette.IsVisible = true;
            Resized?.Invoke();
        }
        syncing = false;
    }
}

/// <summary>A small window with a text and buttons.</summary>
static class Message
{
    /// <summary>Returns the index of the pressed button, or -1 when the window was closed.</summary>
    public static async Task<int> Ask(Window? owner, string text, params string[] buttons)
    {
        int pressed = -1;
        // Three answers can be too long for one row, in Russian for example.
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var window = new Window
        {
            Title = "SnipPro", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, FlowDirection = Flow, Topmost = owner == null,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new(20), Spacing = 20, Children = { new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, row } },
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { Content = buttons[i], IsDefault = i == 0, IsCancel = i == buttons.Length - 1 };
            if (i == 0) button.Classes.Add("accent");
            button.Click += (_, _) => { pressed = index; window.Close(); };
            row.Children.Add(button);
        }
        if (owner != null) await window.ShowDialog(owner);
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.SetResult();
            window.Show();
            window.Activate();
            await closed.Task;
        }
        return pressed;
    }
}

/// <summary>What can be done with a finished picture, whether it comes from the overlay or the editor.</summary>
static class ImageActions
{
    static readonly FilePickerFileType Project = new(T("SnipPro project (keeps everything editable)")) { Patterns = ["*.snippro"] },
        Png = new("PNG") { Patterns = ["*.png"], AppleUniformTypeIdentifiers = ["public.png"] }, Jpeg = new("JPEG") { Patterns = ["*.jpg"], AppleUniformTypeIdentifiers = ["public.jpeg"] };

    public static Task Copy(TopLevel from, BitmapSource image) => from.Clipboard!.SetBitmapAsync(image.Native);

    public static async Task<BitmapSource?> Paste(TopLevel from) =>
        await from.Clipboard!.TryGetBitmapAsync() is { } picture ? Imaging.Normalize(new BitmapSource(picture.PixelSize.Width, picture.PixelSize.Height, () => picture)) : null;

    /// <summary>Asks where to save. Returns the path, or null when cancelled or failed.</summary>
    public static async Task<string?> SaveAs(Window owner, PaintDocument picture, string? path = null)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new()
        {
            SuggestedFileName = path == null ? Dated("Snip") : System.IO.Path.GetFileNameWithoutExtension(path), DefaultExtension = ProjectFile.Is(path) ? "snippro" : "png", ShowOverwritePrompt = true,
            FileTypeChoices = ProjectFile.Is(path) ? [Project, Png, Jpeg] : [Png, Project, Jpeg],
        });
        return file?.TryGetLocalPath() is { } chosen && await SaveTo(owner, picture, chosen) ? chosen : null;
    }

    public static async Task<bool> SaveTo(Window owner, PaintDocument picture, string path)
    {
        // Redacted areas, including ones in projects from Windows, need an explicit choice before saving editable content.
        var here = (path.ToUpperInvariant(), picture.CoverCount);
        bool keep = false;
        if (ProjectFile.Is(path) && picture.KeepsHidden != here && picture.HidesContent)
            switch (await Message.Ask(owner, T("This project still holds what lies under the redacted areas. Anyone who opens it can move them away."), T("Make permanent"), T("Keep editable"), T("Cancel")))
            {
                case 0: picture.MakePermanent(); break;
                case 1: keep = true; break;
                default: return false;
            }
        try
        {
            if (ProjectFile.Is(path)) ProjectFile.Save(picture, path);
            else Imaging.Save(picture.Flatten(), path);
            if (keep) picture.KeepsHidden = here;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            await Message.Ask(owner, $"{T("Could not save the picture.")}\n\n{e.Message}", T("OK"));
            return false;
        }
    }

    public static async Task<string?> AskForFile(Window owner) => (await owner.StorageProvider.OpenFilePickerAsync(new()
    {
        FileTypeFilter = [new(T("Pictures and projects")) { Patterns = ["*.snippro", "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.ico", "*.webp"] }, new(T("All files")) { Patterns = ["*"] }],
    })) is [var file] ? file.TryGetLocalPath() : null;
}

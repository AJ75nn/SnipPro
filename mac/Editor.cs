using System.Windows;
using System.Windows.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace SnipPro;

/// <summary>
/// A picture that is open for more drawing. It shows no list of layers yet, but keeps groups, hidden layers and everything else of a project as it is.
/// </summary>
sealed class Editor : Window
{
    readonly Board board;
    readonly ToolBar tools;
    readonly Viewbox view;
    readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0), Opacity = 0.7, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    /// <summary>The project file it came from or was saved to. Flat pictures are never written over without asking.</summary>
    string? path;
    bool closing, dragging;

    public event Action? SnipRequested;

    public Editor(PaintDocument picture, string? path = null)
    {
        this.path = ProjectFile.Is(path) ? path : null;
        (Width, Height, MinWidth, MinHeight, WindowStartupLocation) = (1100, 760, 560, 480, WindowStartupLocation.CenterScreen);
        board = new Board(picture) { ClipToBounds = false };
        tools = new ToolBar(board) { VerticalAlignment = VerticalAlignment.Top, Margin = new(4) };
        // Shown in its real size, or smaller when it does not fit.
        view = new Viewbox { Child = board, Stretch = Avalonia.Media.Stretch.Uniform, Margin = new(24) };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(4), FlowDirection = Flow, Children =
        {
            Ui.Button("area", T("Hide this window and snip the screen"), () => SnipRequested?.Invoke()), Ui.Button("folder", Tip("Open", "Ctrl+O"), Open), Ui.Button("save", T("Save ({0}). Save as: {1}", Keys("Ctrl+S"), Keys("Ctrl+Shift+S")), () => Save(false)), Ui.Button("copy", Tip("Copy", "Ctrl+C"), Copy),
            Ui.Divider(), Ui.Button("undo", Tip("Undo", "Ctrl+Z"), board.Undo), Ui.Button("redo", Tip("Redo", "Ctrl+Shift+Z"), board.Redo), Ui.Button("bin", Tip("Delete", "Del"), board.Delete), status,
        } };
        Button fold = null!;
        fold = Ui.Button(new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 18, Height = 18, Fill = new Avalonia.Media.SolidColorBrush(0xFF8956F6)
        }, T("Collapse"), ToggleTools);
        void ToggleTools()
        {
            top.IsVisible = tools.IsVisible = !tools.IsVisible;
            string label = T(tools.IsVisible ? "Collapse" : "Show all the tools for drawing and editing");
            ToolTip.SetTip(fold, label);
            Avalonia.Automation.AutomationProperties.SetName(fold, label);
        }
        fold.HorizontalAlignment = HorizontalAlignment.Left;
        fold.VerticalAlignment = VerticalAlignment.Top;
        fold.Margin = new(4);
        top.Margin = new(46, 4, 4, 4);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(tools, Dock.Left);
        var desk = new Border { Background = new Avalonia.Media.SolidColorBrush(0x18808080), ClipToBounds = true, Child = view };
        Content = new Grid { Children = { new DockPanel { Children = { top, tools, desk } }, fold } };

        desk.PointerPressed += (_, _) => { board.CommitText(); board.Unpick(); board.Focus(); };
        board.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            bool typing = board.IsTyping;
            board.CommitText();
            board.Focus();
            // A click beside a text only ends the typing.
            if (!typing && e.Properties.IsLeftButtonPressed) dragging = board.Press(board.PixelAt(e), e.ClickCount);
        };
        board.PointerMoved += (_, e) =>
        {
            var p = board.PixelAt(e);
            if (dragging) board.MoveTo(p, e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Meta));
            else board.Cursor = board.CursorAt(p);
        };
        board.PointerReleased += (_, _) => Release();
        board.PointerCaptureLost += (_, _) => Release();
        board.Changed += Refresh;
        LayoutUpdated += (_, _) => Fit();
        Opened += (_, _) => board.Focus();
        Refresh();
    }

    public Board Board => board;
    public bool Dirty => board.Doc.Dirty;

    void Release()
    {
        if (!dragging) return;
        dragging = false;
        board.Release();
    }

    /// <summary>Pictures come from screens like this one, so one of their pixels is one of the display.</summary>
    void Fit()
    {
        board.Density = RenderScaling;
        (view.MaxWidth, view.MaxHeight) = (board.Doc.Width / RenderScaling, board.Doc.Height / RenderScaling);
        if (view.Bounds.Width <= 0) return;
        double px = board.Doc.Width / view.Bounds.Width;
        if (Math.Abs(px - board.Px) < 1e-6) return;
        board.Px = px;
        board.InvalidateVisual();
    }

    void Refresh() => Title = $"{(Dirty ? "• " : "")}{(path == null ? T("Untitled") : Path.GetFileNameWithoutExtension(path))} – SnipPro";

    async void Open()
    {
        if (await ImageActions.AskForFile(this) is { } file) await OpenFile(file);
    }

    /// <summary>Shows a file in place of the picture, after asking about unsaved work.</summary>
    public async Task OpenFile(string file)
    {
        try
        {
            var picture = Read(file);
            if (!await MayDrop()) return;
            path = ProjectFile.Is(file) ? file : null;
            board.Doc = picture;
            status.Text = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException) { await Message.Ask(this, $"{T("Could not open this file as a picture.")}\n\n{e.Message}", T("OK")); }
    }

    public static PaintDocument Read(string file)
    {
        if (ProjectFile.Is(file)) return ProjectFile.Load(file);
        // The size is looked at before the pixels are, because a few bytes in a file can stand for gigabytes of them.
        using (var stream = File.OpenRead(file))
            if (BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None) is var size && (size.PixelWidth > PaintDocument.MaxSide || size.PixelHeight > PaintDocument.MaxSide))
                throw new InvalidDataException($"{size.PixelWidth} × {size.PixelHeight}");
        return new PaintDocument(Imaging.Load(file));
    }

    async void Copy()
    {
        board.CommitText();
        await ImageActions.Copy(this, board.Doc.Flatten());
        status.Text = T("Copied the picture");
    }

    async void Paste()
    {
        if (await ImageActions.Paste(this) is { } image) board.Add(Mark.Picture(image, default), pick: true);
        else status.Text = T("There is no picture on the clipboard");
    }

    async void Save(bool elsewhere) => await SaveNow(elsewhere);

    async Task<bool> SaveNow(bool elsewhere)
    {
        board.CommitText();
        var picture = board.Doc;
        int layers = picture.Layers.Count;
        string? to = path != null && !elsewhere ? await ImageActions.SaveTo(this, picture, path) ? path : null : await ImageActions.SaveAs(this, picture, path);
        // Making redacted areas permanent can delete layers. The pick goes by their place, so it would be on another element then.
        if (picture.Layers.Count != layers) board.Unpick();
        if (to == null) return false;
        if (ProjectFile.Is(to)) path = to;
        picture.MarkSaved();
        status.Text = ProjectFile.Is(to) ? T("Saved") : T("Saved as one flat picture. To edit the pieces later, also save a SnipPro project ({0})", ".snippro");
        return true;
    }

    /// <summary>Asks about unsaved work. False when the user wants to stay with it.</summary>
    async Task<bool> MayDrop()
    {
        board.CommitText();
        if (!Dirty) return true;
        return await Message.Ask(this, T("Save this picture first?"), T("Save"), T("Don't save"), T("Cancel")) switch { 0 => await SaveNow(false), 1 => true, _ => false };
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        board.CommitText();
        if (closing || !Dirty) return;
        e.Cancel = true;
        await TryClose();
    }

    /// <summary>Closes the window after asking about unsaved work. False when the user wants to stay with it.</summary>
    public async Task<bool> TryClose()
    {
        if (!await MayDrop()) return false;
        closing = true;
        Close();
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || board.IsTyping || tools.IsTyping) return;
        bool command = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape: board.Unpick(); break;
            case Key.Delete or Key.Back: board.Delete(); break;
            case Key.O when command: Open(); break;
            case Key.S when command: Save(shift); break;
            case Key.C when command: Copy(); break;
            case Key.V when command: Paste(); break;
            case Key.W when command: Close(); break;
            case Key.Z when command && shift: board.Redo(); break;
            case Key.Z when command: board.Undo(); break;
            case Key.V when !command: board.SetTool(null); break;
            default: e.Handled = false; break;
        }
    }
}

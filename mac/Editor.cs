using System.Windows;
using System.Windows.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace SnipPro;

/// <summary>
/// A picture that is open for more drawing. Groups, hidden layers and other project data survive edits.
/// </summary>
sealed partial class Editor : Window
{
    readonly Board board;
    readonly ToolBar tools;
    readonly Viewbox view;
    readonly Button mode, delay;
    internal void RefreshChoices() => SnipPro.Launcher.RefreshChoices(mode,delay);
    readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0), Opacity = 0.7, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    /// <summary>The project file it came from or was saved to. Flat pictures are never written over without asking.</summary>
    string? path;
    bool closing, dragging;

    public event Action? SnipRequested;
    public event Action<int>? Configure;
    public event Action? PastRequested;
    public event Action? AddRequested;
    public event Action? NewRequested;
    public event Action? ChoicesChanged;

    public Editor(PaintDocument picture, string? path = null)
    {
        this.path = ProjectFile.Is(path) ? path : null;
        (Width, Height, MinWidth, MinHeight, WindowStartupLocation) = (1100, 760, 560, 480, WindowStartupLocation.CenterScreen);
        board = new Board(picture) { ClipToBounds = false, EditorMode = true };
        tools = new ToolBar(board) { VerticalAlignment = VerticalAlignment.Top, Margin = new(4) };
        // Shown in its real size, or smaller when it does not fit.
        view = new Viewbox { Child = board, Stretch = Avalonia.Media.Stretch.Uniform, Margin = new(24) };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(4), FlowDirection = Flow, Children =
        {
            Ui.Button("area", T("Hide this window and snip the screen"), () => SnipRequested?.Invoke()), Ui.Button("folder", Tip("Open", "Ctrl+O"), Open), Ui.Button("save", T("Save ({0}). Save as: {1}", Keys("Ctrl+S"), Keys("Ctrl+Shift+S")), () => Save(false)), Ui.Button("copy", Tip("Copy", "Ctrl+C"), Copy),
            Ui.Divider(), Ui.Button("undo", Tip("Undo", "Ctrl+Z"), board.Undo), Ui.Button("redo", Tip("Redo", "Ctrl+Shift+Z"), board.Redo), Ui.Button("bin", Tip("Delete", "Del"), board.Delete), status,
        } };
        top.Children.Insert(1, Ui.Button("video", T("Recording settings"), () => Configure?.Invoke(4)));
        top.Children.Insert(2, Ui.Button("add", T("Add a new snip to this picture as a new layer"), () => AddRequested?.Invoke()));
        void Change(Preferences p) { p.Save(); ChoicesChanged?.Invoke(); }
        mode = Ui.Button("area", T("What to snip"), () => {});
        mode.Click += (_, _) => SnipPro.Launcher.ModeMenu(mode, Change);
        delay = Ui.Button("delay", T("Delay before the snip"), () => {});
        RefreshChoices();
        delay.Click += (_, _) => SnipPro.Launcher.DelayMenu(delay, Change);
        top.Children.Insert(3, mode);
        top.Children.Insert(4, delay);
        top.Children.Insert(5, Ui.Divider());
        top.Children.Insert(6, Ui.Button("new", Tip("New picture", "Ctrl+N"), () => NewRequested?.Invoke()));
        Border header = null!, side = null!;
        bool layersOpen = false;
        var layers = new LayerList(board) { IsVisible = false };
        top.Children.Insert(top.Children.Count - 1, Ui.Button("layers", T("Layers"), () => layers.IsVisible = layersOpen = !layers.IsVisible));
        top.Children.Insert(top.Children.Count - 1, Ui.Button("history", T("Past snips"), () => PastRequested?.Invoke()));
        top.Children.Insert(top.Children.Count - 1, Ui.Button("settings", T("Settings"), () => Configure?.Invoke(0)));
        AddPictureTools(top);
        top.Children.Remove(status);
        top.Children.Insert(9,Ui.Button("cut",Tip("Cut","Ctrl+X"),Cut));
        top.Children.Insert(11,Ui.Button("paste",Tip("Paste","Ctrl+V"),Paste));
        var footer = StatusBar();
        DockPanel.SetDock(footer,Dock.Bottom);
        var photo = (Button)top.Children[0];
        photo.Content = Ui.Picture("camera");
        photo.Background = Avalonia.Media.Brushes.White;
        photo.Foreground = Avalonia.Media.Brushes.Black;
        var video = (Button)top.Children[1];
        video.Background = new Avalonia.Media.SolidColorBrush(0xffff3b30);
        video.Foreground = Avalonia.Media.Brushes.White;
        Button fold = null!;
        fold = Ui.Button("mark", T("Collapse"), ToggleTools);
        fold.Background = new Avalonia.Media.SolidColorBrush(0xff6462f0);
        fold.Foreground = Avalonia.Media.Brushes.White;
        void ToggleTools()
        {
            top.IsVisible = tools.IsVisible = !tools.IsVisible;
            header.IsVisible = side.IsVisible = top.IsVisible;
            footer.IsVisible = top.IsVisible;
            layers.IsVisible = top.IsVisible && layersOpen;
            string label = T(tools.IsVisible ? "Collapse" : "Show all the tools for drawing and editing");
            ToolTip.SetTip(fold, label);
            Avalonia.Automation.AutomationProperties.SetName(fold, label);
        }
        fold.HorizontalAlignment = HorizontalAlignment.Left;
        fold.VerticalAlignment = VerticalAlignment.Top;
        fold.Margin = new(4);
        top.Margin = default;
        header = Settings.Panel(new ScrollViewer { Content = top, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        header.Margin = new(48,4,4,4); header.Padding = new(5,3);
        side = Settings.Panel(new ScrollViewer { Content = tools, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        side.Padding = new(2); side.Margin = new(4); side.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(side, Dock.Left);
        DockPanel.SetDock(layers, Dock.Right);
        viewport.Content = view;
        SetZoom(0);
        var desk = new Border { Background = new Avalonia.Media.SolidColorBrush(0x18808080), ClipToBounds = true, Child = viewport };
        Content = new Grid { Children = { new DockPanel { Children = { header, footer, side, layers, desk } }, fold } };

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
        double ratio = (zoom == 0 ? 1 : zoom)/RenderScaling;
        (view.MaxWidth, view.MaxHeight) = (board.Doc.Width * ratio, board.Doc.Height * ratio);
        if (zoom > 0) (view.Width,view.Height) = (view.MaxWidth,view.MaxHeight);
        if (view.Bounds.Width <= 0) return;
        double px = board.Doc.Width / view.Bounds.Width;
        double factor = RenderScaling / px;
        percent.Text = $"{factor*100:0}%";
        updatingScale = true;
        scale.Value = Math.Clamp(Math.Log2(factor),scale.Minimum,scale.Maximum);
        updatingScale = false;
        if (Math.Abs(px - board.Px) < 1e-6) return;
        board.Px = px;
        board.InvalidateVisual();
    }

    void Refresh()
    {
        Title = $"{(Dirty ? "• " : "")}{(path == null ? T("Untitled") : Path.GetFileNameWithoutExtension(path))} – SnipPro";
        dimensions.Text = $"{board.Doc.Width} × {board.Doc.Height} px";
    }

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
        await ImageActions.Copy(this, board.CopyPixels());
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
        if (e.Handled || board.IsTyping || tools.IsTyping || e.Source is TextBox) return;
        bool command = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape: board.ClearSelection(); board.Unpick(); break;
            case Key.A when command: board.SelectAll(); break;
            case Key.X when command: Cut(); break;
            case Key.D when command: board.TransformPicture(doc => doc.DuplicateLayer()); break;
            case Key.D0 when command: SetZoom(0); break;
            case Key.D1 when command: SetZoom(1); break;
            case Key.OemPlus or Key.Add when command: ZoomBy(1.25); break;
            case Key.OemMinus or Key.Subtract when command: ZoomBy(.8); break;
            case Key.B when !command: board.SetTool(Tool.Brush); break;
            case Key.P when !command: board.SetTool(Tool.Pencil); break;
            case Key.E when !command: board.SetTool(Tool.Eraser); break;
            case Key.I when !command: board.SetTool(Tool.Picker); break;
            case Key.T when !command: board.SetTool(Tool.Text); break;
            case Key.M when !command: board.SetTool(Tool.Select); break;
            case Key.Delete or Key.Back: board.Delete(); break;
            case Key.O when command: Open(); break;
            case Key.N when command: NewRequested?.Invoke(); break;
            case Key.OemComma when command: Configure?.Invoke(0); break;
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

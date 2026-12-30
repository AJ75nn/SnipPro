using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>The Paint-style editor. Drawing lives in <see cref="CanvasView"/>; this is the toolbars, files and shortcuts around it.</summary>
sealed partial class EditorWindow : Window
{
    /// <summary>A line of the layer list: a layer, or the heading of a group, which has the index -1.</summary>
    internal sealed record LayerRow(int Index, string? Group, string Name, ImageSource? Thumbnail, bool Visible, bool Locked, bool Open)
    {
        public bool IsGroup => Index < 0;
        public string Eye => Visible ? "\uE890" : "\uED1A";
        public string Chevron => Open ? "\uE70D" : Lang.Current.RightToLeft ? "\uE76B" : "\uE76C";
        public Visibility LockShown => If(Locked);
        public Visibility GroupShown => If(IsGroup);
        public Visibility LayerShown => If(!IsGroup);
        public Thickness Indent => new(!IsGroup && Group != null ? 22 : 2, 0, 8, 0);
    }

    internal static readonly (string Name, string Hex)[] PaletteColors =
    [
        ("Black", "#000000"), ("Gray", "#7F7F7F"), ("Dark red", "#880015"), ("Red", "#ED1C24"), ("Orange", "#FF7F27"),
        ("Yellow", "#FFF200"), ("Green", "#22B14C"), ("Light blue", "#00A2E8"), ("Blue", "#3F48CC"), ("Purple", "#A349A4"),
        ("White", "#FFFFFF"), ("Light gray", "#C3C3C3"), ("Brown", "#B97A57"), ("Pink", "#FFAEC9"), ("Gold", "#FFC90E"),
        ("Cream", "#EFE4B0"), ("Lime", "#B5E61D"), ("Pale blue", "#99D9EA"), ("Blue-gray", "#7092BE"), ("Lavender", "#C8BFE7"),
    ];

    static readonly string[] Writable = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".snippro"];

    static readonly Dictionary<Key, Tool> ToolKeys = new()
    {
        [Key.V] = Tool.Move, [Key.M] = Tool.Select, [Key.N] = Tool.Number, [Key.L] = Tool.Lasso, [Key.P] = Tool.Pencil, [Key.B] = Tool.Brush, [Key.C] = Tool.Calligraphy, [Key.H] = Tool.Highlighter,
        [Key.A] = Tool.Airbrush, [Key.E] = Tool.Eraser, [Key.G] = Tool.Fill, [Key.I] = Tool.Picker, [Key.T] = Tool.Text, [Key.S] = Tool.Shape, [Key.R] = Tool.Redact, [Key.Z] = Tool.Zoom,
    };

    string? path;
    /// <summary>The file that is open, or null.</summary>
    public string? FilePath => path;
    readonly Recovery recovery;
    PaintDocument? unsaved;
    /// <summary>False while the picture is a snip that exists nowhere else yet, so closing asks first.</summary>
    bool kept = true;
    bool blank = true;
    /// <summary>1 shows one picture pixel as one screen pixel.</summary>
    double zoom = 1;
    /// <summary>Set while code updates the controls, so their change events are not taken for user input.</summary>
    bool syncing;

    // What the New button does, and which helpers are shown. All editor windows share both.
    static bool video;
    static SnipMode snip;
    static int delay;
    internal static Aids View = Aids.All;

    PaintDocument Doc => Paper.Doc;

    static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    public bool IsUntouched => blank && !Doc.Dirty && !Paper.HasUncommitted;
    public bool HasUnsavedWork => Doc.Dirty || !kept || Paper.HasUncommitted;

    /// <summary>The window is the small start screen, which only starts snips, until someone wants to edit.</summary>
    bool small;
    int targetIndex;

    /// <param name="small">Begin as the start screen.</param>
    public EditorWindow(bool small = false)
    {
        syncing = true;
        InitializeComponent();
        if (small)
        {
            (MinWidth, MinHeight, Width, Height, ResizeMode) = (0, 0, 560, 260, ResizeMode.CanMinimize);
            ShowParts(small: true);
        }
        foreach (var (name, hex) in PaletteColors)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var button = new Button
            {
                Style = (Style)FindResource("SmallButton"), Width = double.NaN, Height = 23, Margin = new Thickness(0),
                Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(color), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray },
            };
            button.SetBinding(ToolTipProperty, Bind(name));
            button.Click += (_, _) => PickColor(color, Swatch2.IsChecked == true);
            button.MouseRightButtonUp += (_, _) => PickColor(color, true);
            Palette.Children.Add(button);
        }
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            var icon = new System.Windows.Shapes.Path { Data = Shapes.Icon(kind), Style = (Style)FindResource("IconPath"), StrokeThickness = 1.2 };
            var button = new RadioButton { Style = (Style)FindResource("SmallButton"), Width = 27, Height = 27, Tag = kind, Content = icon, IsChecked = kind == Paper.Shape };
            button.SetBinding(ToolTipProperty, Bind(Shapes.Name(kind)));
            ShapeGallery.Children.Add(button);
        }
        // Icon fonts have no letters, so text in them would be empty boxes.
        FontBox.ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Where(f => !f.Contains("Icons") && !f.Contains("MDL2")).Order().ToList();
        FontBox.SelectedItem = Paper.Font.Family;
        FontSizeBox.ItemsSource = new double[] { 8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 60, 72, 96, 144 };
        FontSizeBox.SelectedItem = Paper.Font.Size;
        SpeedBox.ItemsSource = Speeds.Select(s => $"{s.ToString(CultureInfo.InvariantCulture)}×").ToList();
        Swatch1.IsChecked = true;
        LayerList.ItemsSource = rows;
        syncing = false;

        foreach (var ruler in new[] { TopRuler, LeftRuler })
        {
            ruler.Paper = Paper;
            // A guide that comes out of the ruler has to be seen.
            ruler.PreviewMouseLeftButtonDown += (_, _) => { View |= Aids.Guides; ShowView(); };
        }
        Paper.LayoutUpdated += (_, _) => ShowRulers();
        FilmLine.Sought += Line_Sought;
        FilmLine.Picked += Line_Picked;
        // Drawing on a video that plays would only show the beginning of a stroke in the right place.
        Paper.PreviewMouseDown += (_, _) => Stand();
        FilmScroll.SizeChanged += (_, _) => FilmLine.InvalidateMeasure();
        // Another window may have changed what they share.
        Activated += (_, _) => { ShowSnip(); ShowView(); ShowPast(); if (this.small) Pulse(); };
        ShowSnip();
        ShowPast();
        ShowView();
        BrushRing.Track(Paper, () => BrushDiameter);
        Paper.StatusChanged += ShowStatus;
        Paper.Picked += ShowStyleOf;
        Paper.Hint += text => HintStatus.Text = text;
        Paper.ColorPicked += (color, second) => { PickColor(color, second); HintStatus.Text = T("Picked {0}", Ltr(ColorPicker.Hex(color))); };
        Paper.ZoomClicked += (at, zoomIn) => ZoomAt(Paper.TranslatePoint(at, Scroller), zoom * (zoomIn ? 2 : 0.5));
        // Clicking the paper must not scroll it into view and make it jump.
        Paper.RequestBringIntoView += (_, e) => e.Handled = e.OriginalSource == Paper;
        DpiChanged += (_, _) => SetZoom(zoom);
        Loaded += (_, _) => { ZoomToShow(); Paper.Focus(); };

        Swatch1.IsChecked = true;
        SelectTool(Tool.Brush);
        SetDocument(PaintDocument.Blank(1152, 648));
        ShowTexts();
        Lang.Changed += ShowTexts;
        recovery = new Recovery(Unsaved, () => reel?.Folder);
    }

    /// <summary>Notes unsaved work at once.</summary>
    internal void Note()
    {
        recovery.Look();
        recovery.Finish();
    }

    /// <summary>What would be lost now. A video that was opened from a file is still there, only the work on it is lost.</summary>
    PaintDocument? Unsaved()
    {
        if (!Doc.Dirty && kept || reel is { Own: false }) return unsaved = null;
        return unsaved != null && unsaved.IsSameAs(Doc) ? unsaved : unsaved = Doc.Snapshot();
    }

    /// <summary>Fills in the texts that are put together in code. All others follow the language by themselves.</summary>
    void ShowTexts()
    {
        syncing = true;
        PickColor(Paper.Color1, false);
        PickColor(Paper.Color2, true);
        syncing = false;
        ShowShortcut();
        ShowSnip();
        ShowStroke();
        // The arrows of closed groups change sides with the language, and the rows would not notice that.
        syncing = true;
        rows.Clear();
        ShowDocument();
        SetZoom(zoom);
    }

    /// <summary>Shows the keys that start a snip.</summary>
    public void ShowShortcut() => HintStatus.Text = StartText.Text = HotkeyHint;

    void ShowParts(bool small)
    {
        this.small = small;
        foreach (var part in new UIElement[] { AddButton, EditCommands, StatusPart, ToolsPart, SidePart, PaperPart }) part.Visibility = If(!small);
        FilmPart.Visibility = If(!small && IsVideo);
        EditButton.Visibility = StartText.Visibility = StartPanel.Visibility = CollapseButton.Visibility = If(small);
        NewSnip.Visibility = If(!small);
        PhotoLabel.Visibility = VideoLabel.Visibility = MethodName.Visibility = If(small);
        PhotoButton.Width = VideoButton.Width = small ? double.NaN : 36;
        PhotoButton.Padding = VideoButton.Padding = small ? new Thickness(12, 0, 12, 0) : new Thickness(0);
        if (small) targetIndex = Commands.Children.IndexOf(Targets);
        ((Panel)Targets.Parent).Children.Remove(Targets);
        if (small) TargetSlot.Children.Add(Targets);
        else Commands.Children.Insert(targetIndex, Targets);
        Pulse();
    }

    /// <summary>Turns the start screen into the editor, in the middle of the monitor it is on.</summary>
    public void ShowEditor()
    {
        if (!small) return;
        ShowParts(small: false);
        var (at, work) = (Native.Bounds(this), System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea);
        double scale = Native.ScaleAt(at.X + at.Width / 2, at.Y + at.Height / 2);
        int width = Math.Min((int)(1280 * scale), work.Width), height = Math.Min((int)(880 * scale), work.Height);
        Native.Place(this, new Int32Rect(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        (MinWidth, MinHeight, ResizeMode) = (1230, 740, ResizeMode.CanResize);
        ShowDocument();
        // How far to zoom depends on the room for the paper, which there was none of until now.
        UpdateLayout();
        ZoomToShow();
        Paper.Focus();
    }

    internal bool IsStart => small;

    void Pulse()
    {
        var transform = (ScaleTransform)Primary.RenderTransform;
        var beat = small && Motion.On ? new DoubleAnimation(1, 1.055, TimeSpan.FromMilliseconds(475))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }, RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true
        } : null;
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, beat);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
        ActionLabel.BeginAnimation(OpacityProperty, beat == null ? null : new DoubleAnimation(1, 0.16, TimeSpan.FromMilliseconds(475))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseIn }, RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true
        });
    }

    void Collapse_Click(object sender, RoutedEventArgs e) => App.Current.Collapse(this);

    void Source_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = ((ToggleButton)sender).IsChecked == true;
        if (sender == CameraSource) RecordChoice.Camera = enabled;
        else if (sender == SoundSource) RecordChoice.Sound = enabled;
        else RecordChoice.Microphone = enabled;
        UpdateQuality();
    }

    void Quality_Click(object sender, RoutedEventArgs e) => App.Current.ShowSettings(this, recording: true);

    void UpdateQuality() => QualityText.Text = RecordingProfile.Current.Summary(null, RecordChoice.Sound || RecordChoice.Microphone);

    void EditMode_Click(object sender, RoutedEventArgs e) => ShowEditor();

    static string HotkeyHint => App.HotkeyName == null ? T("Click the tray icon to snip.") : T("Press {0} anywhere to snip", Keys(App.HotkeyName));

    // ---- Files -------------------------------------------------------------------------------------------------

    void SetDocument(PaintDocument doc, Reel? video = null)
    {
        // An old document can still change when the player tells about its last frame.
        Doc.Changed -= ShowDocument;
        doc.Changed += ShowDocument;
        ShowReel(doc, video);
        Paper.Doc = doc;
        ShowDocument();
        ZoomToShow();
    }

    /// <summary>Loads a fresh snip.</summary>
    public void Load(PaintDocument snip)
    {
        path = null;
        blank = kept = false;
        SetDocument(snip);
        SelectTool(Tool.Move);
        HintStatus.Text = snip.Layers.Count > 1 ? T("Every piece is a layer: click one to move or change it") : HotkeyHint;
    }

    /// <summary>Adds a snip to the picture that is open.</summary>
    public void AddSnip(IReadOnlyList<Layer> parts)
    {
        SelectTool(Tool.Move);
        Paper.AddSnip(parts, VisibleCorner());
    }

    /// <summary>A spot of the picture near the top left of what is on screen, for new pieces.</summary>
    Point VisibleCorner() => Scroller.TranslatePoint(new Point(20, 20), Paper) is var p ? new Point(Math.Max(0, p.X), Math.Max(0, p.Y)) : default;

    /// <summary>Offers to save unsaved work. False means the user wants to stay.</summary>
    bool MayDiscard()
    {
        Paper.Commit();
        if (!Doc.Dirty && kept) return true;
        string question = path == null ? T(IsVideo ? "Save this video first?" : "Save this picture first?") : T("Save “{0}” first?", Path.GetFileName(path));
        return Message.Ask(this, question, MessageBoxImage.None, T("Save"), T("Don't save"), T("Cancel")) switch
        {
            0 => Save(false),
            1 => true,
            _ => false,
        };
    }

    void New_Click(object sender, RoutedEventArgs e)
    {
        if (!MayDiscard()) return;
        path = null;
        blank = kept = true;
        SetDocument(PaintDocument.Blank(1152, 648));
    }

    async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!MayDiscard()) return;
        var dialog = new OpenFileDialog { Filter = ImageActions.OpenFilter };
        if (dialog.ShowDialog(this) != true) return;
        await OpenFile(dialog.FileName);
    }

    void ShowPast() => PastButton.Visibility = If(PastSnips.On || PastSnips.All.Count > 0);

    void Past_Click(object sender, RoutedEventArgs e) => App.Current.ShowPast();

    void File_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    /// <summary>Dropped pictures join the one that is open. Projects and videos, and everything on an unused window, are opened.</summary>
    async void File_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        var at = e.GetPosition(Paper);
        Activate();
        foreach (string file in files)
        {
            if (IsUntouched) { ShowEditor(); await OpenFile(file); }
            else if (ProjectFile.Is(file) || ProjectFile.IsVideo(file)) App.Current.OpenFiles([file]);
            else
            {
                try
                {
                    var picture = Imaging.Load(file);
                    Stand();
                    SelectTool(Tool.Move);
                    Paper.Paste(picture, Doc.Area.Contains(at) ? at : VisibleCorner(), Path.GetFileNameWithoutExtension(file));
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
                {
                    Message.Show($"{T("Could not open this file as a picture.")}\n\n{x.Message}", MessageBoxImage.Error, this);
                }
            }
        }
    }

    void Save_Click(object sender, RoutedEventArgs e) => Save(false);

    bool Save(bool asNew)
    {
        if (IsVideo) return SaveVideo(asNew);
        Paper.Commit();
        if (path == null || asNew)
        {
            if (ImageActions.SaveAs(Doc, this, path) is not { } chosen) return false;
            path = chosen;
        }
        else if (!ImageActions.SaveTo(Doc, path, this)) return false;
        blank = false;
        kept = true;
        Doc.MarkSaved();
        HintStatus.Text = Doc.Layers.Count > 1 && !ProjectFile.Is(path) ? T("Saved as one flat picture. To edit the pieces later, also save a SnipPro project ({0})", Keys("Ctrl+Shift+S")) : T("Saved");
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = e.Cancel || !MayDiscard();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Lang.Changed -= ShowTexts;
        recovery.Dispose();
        player?.Dispose();
        FilmLine.Load(null, null);
        reel?.Dispose();
    }

    // ---- Showing state -----------------------------------------------------------------------------------------

    void ShowDocument()
    {
        syncing = true;
        ShowRows();
        LayerOpacity.Value = Math.Round(Doc.Active.Opacity * 100);
        LayerOpacityText.Text = Percent(Doc.Active.Opacity);
        var picked = Doc.Selection;
        LayerUp.IsEnabled = picked[^1] < Doc.Layers.Count - 1 || Doc.Active.Group != null;
        LayerDown.IsEnabled = picked[0] > 0;
        LayerMerge.IsEnabled = Doc.ActiveIndex > 0 || picked.Count > 1;
        LayerDelete.IsEnabled = LayerMergeAll.IsEnabled = Doc.Layers.Count > 1;
        GroupButton.IsEnabled = Doc.CanGroup;
        LockButton.Content = AllLocked ? "\uE785" : "\uE72E";
        syncing = false;
        ShowFilm();
        ShowNext();
        SizeStatus.Text = Ltr($"{Doc.Width} × {Doc.Height} px");
        Title = small ? "SnipPro" : $"{(Doc.Dirty || !kept ? "• " : "")}{(path == null ? reel?.Name ?? T(blank ? "Untitled" : IsVideo ? "Recording" : "Snip") : Path.GetFileName(path))} - SnipPro";
        ShowStatus();
    }

    static readonly ConditionalWeakTable<Mark, ImageSource> Thumbnails = [];

    static ImageSource ThumbnailOf(Layer layer) => layer.Image ?? layer.Mark!.Image ?? Thumbnails.GetValue(layer.Mark!, mark =>
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open()) mark.Draw(dc);
        drawing.Freeze();
        return new DrawingImage(drawing);
    });

    /// <summary>Sets the style controls to the look of a picked element, so changing one thing leaves the rest as it was.</summary>
    void ShowStyleOf(Mark mark)
    {
        if (mark.Image != null) return;
        if (mark.IsCover)
        {
            // The color stays that of the pen, or the next stroke would be black.
            Paper.Cover = mark.Cover;
            foreach (var button in Covers.Children.OfType<RadioButton>()) button.IsChecked = Equals(button.Tag, mark.Cover);
            ShowOptions();
            return;
        }
        syncing = true;
        PickColor(mark.Color, false);
        Paper.StrokeOpacity = mark.Opacity;
        OpacitySlider.Value = mark.Opacity * 100;
        if (mark.IsText)
        {
            Paper.Font = mark.Font;
            FontBox.SelectedItem = mark.Font.Family;
            FontSizeBox.SelectedItem = mark.Font.Size;
            (BoldBox.IsChecked, ItalicBox.IsChecked, UnderlineBox.IsChecked) = (mark.Font.Bold, mark.Font.Italic, mark.Font.Underline);
        }
        else if (!mark.IsNumber)
        {
            Paper.StrokeSize = mark.Size;
            SizeSlider.Value = mark.Size;
        }
        if (mark.Tool == Tool.Shape)
        {
            OutlineBox.IsChecked = Paper.Outline = mark.Outline;
            FillBox.IsChecked = Paper.Filled = mark.Fill != null;
            if (mark.Fill is { } fill) PickColor(fill, true);
        }
        syncing = false;
        ShowStroke();
        ShowOptions();
    }

    /// <summary>Shows the options that fit the tool or the picked elements.</summary>
    void ShowOptions()
    {
        var marks = Paper.Elements.Select(e => e.Mark).ToList();
        bool Fits(Tool tool, Func<Mark, bool> kind) => marks.Count == 0 ? Paper.Tool == tool : marks.Any(kind);
        ShapeOptions.Visibility = If(Fits(Tool.Shape, m => m is { Image: null, Tool: Tool.Shape }));
        TextOptions.Visibility = If(Fits(Tool.Text, m => m.IsText));
        ArrangeOptions.Visibility = If(Paper.Tool == Tool.Move && (!IsVideo || marks.Count > 0));
        FilmOptions.Visibility = If(IsVideo && Paper.Tool == Tool.Move && marks.Count == 0);
        AlignButtons.IsEnabled = Fields.IsEnabled = marks.Count > 0;
        SpreadXButton.IsEnabled = SpreadYButton.IsEnabled = Paper.CanDistribute;
        RedactOptions.Visibility = If(Fits(Tool.Redact, m => m.IsCover));
        // Size and opacity do nothing to a redacted area.
        StrokeOptions.Visibility = If(marks.Count == 0 ? Paper.Tool is not (Tool.Redact or Tool.Focus) : !marks.TrueForAll(m => m.IsCover || m.IsFocus));
        NumberOptions.Visibility = If(Paper.Tool == Tool.Number);
        // The gallery is for new shapes only.
        ShapeGallery.Visibility = If(Paper.Tool == Tool.Shape);
    }

    void ShowNext()
    {
        if (NextBox.IsKeyboardFocused) return;
        syncing = true;
        NextBox.Text = Paper.Numbers.Next(Doc.Marks);
        syncing = false;
    }

    void Next_Changed(object sender, TextChangedEventArgs e)
    {
        if (!syncing) Paper.Numbers.Set(NextBox.Text);
    }

    void NumberStyle_Click(object sender, RoutedEventArgs e)
    {
        Paper.Numbers.Restart();
        Paper.Numbers.Set((string)((FrameworkElement)e.OriginalSource).Tag);
        Paper.Focus();
        ShowNext();
    }

    void ShowStatus()
    {
        UndoButton.IsEnabled = Doc.CanUndo || Paper.HasUncommitted;
        RedoButton.IsEnabled = Doc.CanRedo;
        CutButton.IsEnabled = CropButton.IsEnabled = HasPicked;
        LayerTrim.IsEnabled = Paper.HasArea;
        ShowOptions();
        ShowRulers();
        foreach (TextBox field in PlaceFields) if (!field.IsKeyboardFocused) field.Text = PlaceText(field);
        var box = Paper.SelectionBox;
        SelectionStatus.Text = box.IsEmpty ? "" : T("Selected: {0}", Ltr($"{box.Width:0} × {box.Height:0}{(Paper.Angle % 360 == 0 ? "" : $", {(Paper.Angle % 360 + 360) % 360:0.#}°")}"));
        ShowFilm();
        CursorStatus.Text = Paper.Pointer is { } p ? Ltr($"{p.X:0}, {p.Y:0}") : "";
    }

    /// <summary>An area or an element is picked, so commands work on that and not on the whole picture.</summary>
    bool HasPicked => Paper.HasArea || Paper.Elements.Count > 0;

    void ShowStroke()
    {
        SizeText.Text = Ltr($"{SizeSlider.Value:0} px");
        OpacityText.Text = Percent(OpacitySlider.Value / 100);
    }

    // ---- Tools and style ---------------------------------------------------------------------------------------

    void SelectTool(Tool tool) => Tools.Children.OfType<RadioButton>().First(b => (Tool)b.Tag == tool).IsChecked = true;

    void Tool_Checked(object sender, RoutedEventArgs e)
    {
        BrushRing.Clear();
        Paper.Tool = (Tool)((FrameworkElement)e.OriginalSource).Tag;
        ShowNext();
        HintStatus.Text = Paper.Tool == Tool.Move ? T("{0}+click or draw a frame to pick several. While dragging, {1} stops snapping and {2} makes a copy", Keys("Shift"), Keys("Ctrl"), Keys("Alt"))
            : Paper.Tool == Tool.Focus ? T("Drag a frame around what the video should zoom in on")
            : Paper.Tool is Tool.Select or Tool.Lasso ? T("Drag inside the selected area to move it, or drag a grip to size or turn it") : HotkeyHint;
    }

    void PickColor(Color color, bool second)
    {
        if (second) Paper.Color2 = color; else Paper.Color1 = color;
        (second ? Chip2 : Chip1).Background = new SolidColorBrush(color);
        (second ? Swatch2 : Swatch1).ToolTip = $"{T(second ? "Color 2: right mouse button, shape fill and paper" : "Color 1: left mouse button")}\n{Ltr(ColorPicker.Hex(color))}";
        if (syncing) return;
        if (second) Paper.ApplyStyle(m => m.Fill = color, "fill", m => m.Fill != null);
        else Paper.ApplyStyle(m => m.Color = color, "color");
    }

    void Swap_Click(object sender, RoutedEventArgs e)
    {
        var (one, two) = (Paper.Color1, Paper.Color2);
        syncing = true;
        PickColor(two, false);
        PickColor(one, true);
        syncing = false;
        // Both at once, so that it is one undo step.
        Paper.ApplyStyle(m =>
        {
            m.Color = two;
            if (m.Fill != null) m.Fill = one;
        }, "swap");
    }

    void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        bool second = Swatch2.IsChecked == true;
        if (ColorPicker.Ask(this, second ? Paper.Color2 : Paper.Color1) is { } color) PickColor(color, second);
    }

    void Stroke_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncing) return;
        Paper.StrokeSize = Math.Round(SizeSlider.Value);
        Paper.StrokeOpacity = Math.Round(OpacitySlider.Value) / 100;
        ShowStroke();
        if (sender == OpacitySlider) Paper.ApplyStyle(m => m.Opacity = Paper.StrokeOpacity, "opacity");
        // The size of texts and dots is set in other ways.
        else Paper.ApplyStyle(m => m.Size = Paper.StrokeSize, "size", m => !m.IsText && !m.IsNumber);
    }

    void Shape_Checked(object sender, RoutedEventArgs e)
    {
        if (syncing) return;
        Paper.Commit();
        Paper.Shape = (ShapeKind)((FrameworkElement)e.OriginalSource).Tag;
    }

    void Cover_Click(object sender, RoutedEventArgs e)
    {
        Paper.Cover = (Cover)((FrameworkElement)e.OriginalSource).Tag;
        Paper.ApplyStyle(m => m.Cover = Paper.Cover, "cover", m => m.IsCover);
    }

    void ShapeStyle_Click(object sender, RoutedEventArgs e)
    {
        // A shape with neither outline nor fill would be invisible.
        bool both = OutlineBox.IsChecked != true && FillBox.IsChecked != true;
        if (both) (sender == OutlineBox ? FillBox : OutlineBox).IsChecked = true;
        Paper.Outline = OutlineBox.IsChecked == true;
        Paper.Filled = FillBox.IsChecked == true;
        Paper.ApplyStyle(m =>
        {
            if (both || sender == OutlineBox) m.Outline = Paper.Outline;
            if (both || sender == FillBox) m.Fill = Paper.Filled ? m.Fill ?? Paper.Color2 : null;
            m.Outline |= m.Fill == null;
        }, "shape", m => m.Tool == Tool.Shape);
    }

    void Font_Changed(object sender, RoutedEventArgs e)
    {
        if (syncing) return;
        // A picked text may have a size that is not in the list.
        Paper.Font = new TextStyle(FontBox.SelectedItem as string ?? Paper.Font.Family, FontSizeBox.SelectedItem as double? ?? Paper.Font.Size, BoldBox.IsChecked == true, ItalicBox.IsChecked == true, UnderlineBox.IsChecked == true);
        var font = Paper.Font;
        Paper.ApplyStyle(m => m.Font = sender == FontBox ? m.Font with { Family = font.Family }
            : sender == FontSizeBox ? m.Font with { Size = font.Size }
            : sender == BoldBox ? m.Font with { Bold = font.Bold }
            : sender == ItalicBox ? m.Font with { Italic = font.Italic } : m.Font with { Underline = font.Underline }, $"font {((FrameworkElement)sender).Name}", m => m.IsText);
    }

    // ---- Layers ------------------------------------------------------------------------------------------------

    /// <summary>Layer commands act on the finished picture, so whatever is floating lands first.</summary>
    void OnLayers(Action change)
    {
        Paper.Commit();
        change();
    }

    /// <summary>What the layer list shows, topmost first.</summary>
    readonly ObservableCollection<LayerRow> rows = [];
    readonly HashSet<string> closed = [];

    IReadOnlyList<int> LayersOf(LayerRow row) => row.IsGroup ? Doc.Members(row.Group!) : [row.Index];

    bool AllLocked => Doc.Selection.All(i => Doc.Layers[i].Locked);

    void ShowRows()
    {
        var picked = Doc.Selection.ToHashSet();
        // A closed group can't show that only some of its layers are picked.
        closed.RemoveWhere(g => Doc.Members(g) is var all && all.Any(picked.Contains) && !all.All(picked.Contains));
        var next = new List<LayerRow>();
        for (int i = Doc.Layers.Count - 1; i >= 0; i--)
        {
            var layer = Doc.Layers[i];
            if (layer.Group is { } group && (i == Doc.Layers.Count - 1 || Doc.Layers[i + 1].Group != group))
            {
                var members = Doc.Members(group).Select(m => Doc.Layers[m]).ToList();
                next.Add(new LayerRow(-1, group, NameOf(group), null, members.Any(l => l.Visible), members.All(l => l.Locked), !closed.Contains(group)));
            }
            if (layer.Group == null || !closed.Contains(layer.Group)) next.Add(new LayerRow(i, layer.Group, NameOf(layer), ThumbnailOf(layer), layer.Visible, layer.Locked, false));
        }
        if (!next.SequenceEqual(rows))
        {
            LayerList.SelectedItems.Clear();
            // Only what differs is replaced, so the list keeps its place.
            for (int i = 0; i < next.Count; i++)
            {
                if (i == rows.Count) rows.Add(next[i]);
                else if (rows[i] != next[i]) rows[i] = next[i];
            }
            while (rows.Count > next.Count) rows.RemoveAt(rows.Count - 1);
        }
        var lit = next.Where(r => LayersOf(r).All(picked.Contains)).ToList();
        if (lit.ToHashSet().SetEquals(LayerList.SelectedItems.Cast<LayerRow>())) return;
        LayerList.SelectedItems.Clear();
        foreach (var row in lit) LayerList.SelectedItems.Add(row);
        if (lit.Find(r => r.Index == Doc.ActiveIndex) is { } active) LayerList.ScrollIntoView(active);
    }

    void Layer_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (syncing) return;
        var added = e.AddedItems.Cast<LayerRow>().ToList();
        var removed = e.RemovedItems.Cast<LayerRow>().ToList();
        // The heading of an open group is lit together with its layers. It speaks for them only when it was clicked itself.
        var which = LayerList.SelectedItems.Cast<LayerRow>().Where(r => !r.Open || added.Contains(r)).SelectMany(LayersOf).ToHashSet();
        if (removed.All(r => r.IsGroup)) which.ExceptWith(removed.SelectMany(LayersOf));
        if (which.Count > 0) Paper.Pick(which, added.SelectMany(LayersOf).Cast<int?>().LastOrDefault());
        // Also when nothing changed, because one layer always stays picked.
        ShowDocument();
    }

    static LayerRow RowOf(object part) => (LayerRow)((FrameworkElement)part).DataContext;

    void LayerEye_Click(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        OnLayers(() => Doc.SetVisible(LayersOf(row), !row.Visible));
    }

    void LayerLock_Click(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        OnLayers(() => Doc.SetLocked(LayersOf(row), false));
    }

    void GroupOpen_Click(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        if (!closed.Remove(row.Group!))
        {
            if (Doc.Selection.Intersect(LayersOf(row)).Any()) Paper.Pick(Doc.Selection.Union(LayersOf(row)).ToList());
            closed.Add(row.Group!);
        }
        ShowDocument();
    }

    // ---- Dragging layers

    /// <summary>The row the mouse went down on, and whether the release still has to pick it alone.</summary>
    LayerRow? pressed;
    bool narrowing;
    Point pressedAt;
    /// <summary>Our own layers are being dragged, and where they would land.</summary>
    bool dragging;
    (int Place, string? Group) landing;

    /// <summary>The row under the mouse, unless that is on a button or the rename box in it.</summary>
    static LayerRow? RowAt(object source)
    {
        for (var at = source as DependencyObject; at != null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is ButtonBase or TextBox) return null;
            if (at is ListBoxItem item) return item.DataContext as LayerRow;
        }
        return null;
    }

    void LayerList_Focused(object sender, KeyboardFocusChangedEventArgs e) => Paper.Commit();

    /// <summary>Finishes what is still being typed or drawn. When that moved the rows, it picks what the given one stood for, and returns true.</summary>
    internal bool FinishBefore(LayerRow? row)
    {
        int count = Doc.Layers.Count;
        var layer = row is { IsGroup: false } ? Doc.Layers[row.Index] : null;
        Paper.Commit();
        if (Doc.Layers.Count == count) return false;
        if (row is { IsGroup: true }) Paper.Pick(LayersOf(row));
        else if (layer != null) Paper.Pick(Doc.Layers.ToList().FindIndex(l => l.Mark == layer.Mark && l.Image == layer.Image));
        return true;
    }

    /// <summary>The background stays where it is.</summary>
    internal bool CanDrag => Doc.Selection.All(i => !Doc.Layers[i].Paper);

    void LayerList_Down(object sender, MouseButtonEventArgs e)
    {
        pressed = null;
        var row = RowAt(e.OriginalSource);
        // The rows have moved under the mouse, so the list must not take the click for the one that is there now.
        if (FinishBefore(row)) { e.Handled = true; return; }
        if (row == null || e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            Rename(row);
            return;
        }
        (pressed, pressedAt) = (row, e.GetPosition(LayerList));
        // Clicking one of several picked rows leaves only that one, but not before the release: it can also start a drag of all.
        // The list also ignores a click on its only picked row, but after Esc that has to pick the element again.
        narrowing = Keyboard.Modifiers == ModifierKeys.None && LayerList.SelectedItems.Contains(row) && (LayerList.SelectedItems.Count > 1 || Paper.Elements.Count == 0);
        if (!narrowing) return;
        e.Handled = true;
        (LayerList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    void LayerList_Up(object sender, MouseButtonEventArgs e)
    {
        if (narrowing && pressed != null) Paper.Pick(LayersOf(pressed));
        pressed = null;
        narrowing = false;
    }

    void LayerList_Move(object sender, MouseEventArgs e)
    {
        if (pressed is not { } row || e.LeftButton != MouseButtonState.Pressed) return;
        var by = e.GetPosition(LayerList) - pressedAt;
        if (Math.Abs(by.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(by.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        pressed = null;
        narrowing = false;
        // Close to its edge the list may already have gone on to the next row.
        if (!LayerList.SelectedItems.Contains(row)) Paper.Pick(LayersOf(row));
        if (!CanDrag) return;
        dragging = true;
        try { DragDrop.DoDragDrop(LayerList, new DataObject("SnipPro.Layers", ""), DragDropEffects.Move); }
        finally
        {
            dragging = false;
            DropLine.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Where layers land that are dropped on a row, and which edge of it to mark. No edge means into the group.</summary>
    /// <param name="part">0 is the top of the row and 1 its bottom.</param>
    internal (int Place, string? Group, double? Edge) LandingAt(LayerRow row, double part)
    {
        if (!row.IsGroup)
        {
            // Nothing goes below the background, where it could not be seen.
            bool above = part < 0.5 || Doc.Layers[row.Index].Paper;
            return (above ? row.Index + 1 : row.Index, row.Group, above ? 0 : 1);
        }
        var members = LayersOf(row);
        if (part < 0.3) return (members[^1] + 1, null, 0);
        if (part > 0.7 && !row.Open) return (members[0], null, 1);
        return (members[^1] + 1, row.Group, null);
    }

    void LayerList_DragOver(object sender, DragEventArgs e)
    {
        // Files are for the window.
        if (!dragging && e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        e.Effects = dragging ? DragDropEffects.Move : DragDropEffects.None;
        if (!dragging) return;
        double y = e.GetPosition(LayerList).Y;
        if (Find<ScrollViewer>(LayerList) is { } scroller)
        {
            if (y < 12) scroller.LineUp();
            else if (y > LayerList.ActualHeight - 12) scroller.LineDown();
        }
        var item = ItemsControl.ContainerFromElement(LayerList, (DependencyObject)e.OriginalSource) as ListBoxItem;
        // Beside the rows means below the last one.
        double part = item == null ? 1 : e.GetPosition(item).Y / item.ActualHeight;
        bool beside = item == null;
        item ??= LayerList.ItemContainerGenerator.ContainerFromIndex(rows.Count - 1) as ListBoxItem;
        if (item?.DataContext is not LayerRow row) return;
        var (place, group, edge) = LandingAt(row, part);
        landing = (place, beside ? null : group);
        double top = item.TranslatePoint(default, LayerList).Y;
        DropLine.Height = edge == null ? item.ActualHeight : 2;
        DropLine.Opacity = edge == null ? 0.3 : 1;
        DropLine.Margin = new Thickness(0, Math.Clamp(top + (edge ?? 0) * item.ActualHeight, 0, Math.Max(0, LayerList.ActualHeight - DropLine.Height)), 0, 0);
        DropLine.Visibility = Visibility.Visible;
    }

    void LayerList_DragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

    void LayerList_Drop(object sender, DragEventArgs e)
    {
        if (!dragging && e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        if (dragging && DropLine.Visibility == Visibility.Visible) OnLayers(() => Doc.MoveTo(landing.Place, landing.Group));
    }

    // ---- Renaming

    static T? Find<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null or T) return root as T;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    /// <summary>Renames the picked group, or else the active layer.</summary>
    void Rename()
    {
        if ((rows.FirstOrDefault(r => r.IsGroup && LayersOf(r).SequenceEqual(Doc.Selection)) ?? rows.FirstOrDefault(r => r.Index == Doc.ActiveIndex)) is { } row) Rename(row);
    }

    void Rename(LayerRow row)
    {
        LayerList.ScrollIntoView(row);
        LayerList.UpdateLayout();
        if (Find<TextBox>(LayerList.ItemContainerGenerator.ContainerFromItem(row)) is not { } box) return;
        box.Text = row.Name;
        ShowBox(box, true);
        box.Focus();
        box.SelectAll();
    }

    static void ShowBox(TextBox box, bool on)
    {
        box.Visibility = If(on);
        ((Grid)box.Parent).Children[0].Visibility = on ? Visibility.Hidden : Visibility.Visible;
    }

    void LayerName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        var box = (TextBox)sender;
        if (e.Key == Key.Escape) box.Text = RowOf(box).Name;
        // Leaving the box accepts the name.
        ((UIElement)ItemsControl.ContainerFromElement(LayerList, box)).Focus();
    }

    /// <summary>The right-click menu of a text box takes the focus only for a moment.</summary>
    static bool OnlyMenu(KeyboardFocusChangedEventArgs e) => e.NewFocus is MenuBase or MenuItem;

    void LayerName_Left(object sender, KeyboardFocusChangedEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.Visibility != Visibility.Visible || OnlyMenu(e)) return;
        string name = box.Text.Trim();
        ShowBox(box, false);
        if (box.DataContext is not LayerRow row || name == "" || name == row.Name) return;
        if (!row.IsGroup) { Doc.Rename(row.Index, name); return; }
        int member = LayersOf(row)[0];
        Doc.RenameGroup(row.Group!, name);
        if (closed.Remove(row.Group!)) closed.Add(Doc.Layers[member].Group!);
        ShowDocument();
    }

    // ---- Commands

    void LayerOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!syncing) OnLayers(() => Doc.SetOpacity(Math.Round(LayerOpacity.Value) / 100));
    }

    void DuplicateLayer_Click(object sender, RoutedEventArgs e) => OnLayers(Paper.Duplicate);
    void DeleteLayer_Click(object sender, RoutedEventArgs e) => OnLayers(Paper.DeleteLayers);
    void MergeAll_Click(object sender, RoutedEventArgs e) => OnLayers(Doc.MergeAll);
    void TrimLayer_Click(object sender, RoutedEventArgs e) => Paper.TrimLayer();
    void MergeLayer_Click(object sender, RoutedEventArgs e) => OnLayers(Doc.MergeDown);
    void LayerUp_Click(object sender, RoutedEventArgs e) => OnLayers(() => Doc.MoveLayer(1));
    void LayerDown_Click(object sender, RoutedEventArgs e) => OnLayers(() => Doc.MoveLayer(-1));

    /// <summary>The layer list always keeps room for a few rows, however many options there are.</summary>
    void Side_SizeChanged(object sender, SizeChangedEventArgs e) => Properties.MaxHeight = Math.Max(120, Side.ActualHeight - 275);

    // ---- Arranging ---------------------------------------------------------------------------------------------

    void Arrange_Click(object sender, RoutedEventArgs e)
    {
        // The arrow keys should go on moving what was just lined up.
        if (e.OriginalSource is Button) Paper.Focus();
        Arrange((string)((FrameworkElement)e.OriginalSource).Tag);
    }

    /// <summary>Carries out a command of the arrange and layer menus.</summary>
    internal void Arrange(string command)
    {
        Paper.Commit();
        if (!May(command)) return;
        switch (command)
        {
            case "SpreadX" or "SpreadY": Paper.Distribute(vertical: command == "SpreadY"); break;
            case "Front" or "Back": Doc.MoveToEnd(top: command == "Front"); break;
            case "Up" or "Down": Doc.MoveLayer(command == "Up" ? 1 : -1); break;
            case "Group": Doc.Group(); break;
            case "Ungroup": Doc.Ungroup(); break;
            case "Lock" or "Unlock": Doc.SetLocked(Doc.Selection, !AllLocked); break;
            case "Add": Doc.AddLayer(); break;
            case "Rename": Rename(); break;
            case "Duplicate": Paper.Duplicate(); break;
            case "Delete": Paper.DeleteLayers(); break;
            case "Cut": Cut_Click(this, new()); break;
            case "Copy": Copy_Click(this, new()); break;
            case "Collage":
                Doc.Arrange(Paper.Color2);
                ZoomToShow();
                break;
            case "NoGuides": Doc.SetGuides([]); break;
            case "Permanent": Doc.MakePermanent(); break;
            default: Paper.Align(Enum.Parse<Side>(command)); break;
        }
    }

    bool May(string command) => command switch
    {
        "Group" => Doc.CanGroup,
        "Ungroup" => Doc.Selection.Any(i => Doc.Layers[i].Group != null),
        "Collage" or "Permanent" when IsVideo => false,
        "Collage" => Doc.CanArrange,
        "NoGuides" => Doc.Guides.Count > 0,
        "Permanent" => Doc.HasCovers,
        "SpreadX" or "SpreadY" => Paper.CanDistribute,
        "Delete" or "Front" or "Back" or "Up" or "Down" => Doc.Layers.Count > 1,
        "Lock" or "Unlock" or "Add" or "Rename" or "Duplicate" => true,
        _ => Paper.Elements.Count > 0,
    };

    void ArrangeMenu_Opened(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>())
        {
            item.IsEnabled = May((string)item.Tag);
            if (item.Tag is "Lock" or "Unlock") item.Visibility = If(item.Tag is "Unlock" == AllLocked);
        }
    }

    IEnumerable<TextBox> PlaceFields => [BoxX, BoxY, BoxW, BoxH];

    string PlaceText(TextBox field)
    {
        if (Paper.Elements.Count == 0) return "";
        var box = Paper.SelectionBox;
        var size = Paper.Element?.Frame.Size ?? box.Size;
        return (field == BoxX ? box.X : field == BoxY ? box.Y : field == BoxW ? size.Width : size.Height).ToString("0", CultureInfo.InvariantCulture);
    }

    void AcceptPlace(TextBox field)
    {
        if (field.Text != PlaceText(field) && Whole(field.Text) is { } typed)
        {
            double value = Math.Clamp(typed, -PaintDocument.MaxSide, PaintDocument.MaxSide);
            if (field == BoxX) Paper.Place(x: value);
            else if (field == BoxY) Paper.Place(y: value);
            else if (field == BoxW) Paper.Place(width: value);
            else Paper.Place(height: value);
        }
        field.Text = PlaceText(field);
    }

    void Field_Left(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OriginalSource is TextBox field && !OnlyMenu(e)) AcceptPlace(field);
    }

    void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox field || e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (e.Key == Key.Enter) AcceptPlace(field); else field.Text = PlaceText(field);
        field.SelectAll();
    }

    // ---- Rulers, guides and snapping ---------------------------------------------------------------------------

    void ShowView()
    {
        Paper.Aids = View;
        TopRuler.Visibility = LeftRuler.Visibility = If(View.HasFlag(Aids.Rulers));
        Paper.InvalidateVisual();
    }

    void ShowRulers()
    {
        if (!View.HasFlag(Aids.Rulers) || !Scroller.IsAncestorOf(Paper)) return;
        double scale = zoom / VisualTreeHelper.GetDpi(this).DpiScaleX;
        TopRuler.Show(Paper.TranslatePoint(default, TopRuler).X, scale, Paper.Pointer?.X);
        LeftRuler.Show(Paper.TranslatePoint(default, LeftRuler).Y, scale, Paper.Pointer?.Y);
    }

    /// <summary>Switches a helper on or off in all editors, and remembers it.</summary>
    internal static void SetAid(Aids aid, bool on)
    {
        View = on ? View | aid : View & ~aid;
        Registry.SetValue(SettingsKey, "View", (int)View);
        foreach (var editor in Application.Current.Windows.OfType<EditorWindow>()) editor.ShowView();
    }

    void Settings_Click(object sender, RoutedEventArgs e) => App.Current.ShowSettings(this);

    // ---- Editing -----------------------------------------------------------------------------------------------

    void Undo_Click(object sender, RoutedEventArgs e)
    {
        // Undoing a shape that is still being clicked together only drops it.
        if (Paper.IsDrawing) { Paper.Cancel(); return; }
        Paper.Commit();
        Doc.Undo();
    }

    void Redo_Click(object sender, RoutedEventArgs e)
    {
        Paper.Commit();
        Doc.Redo();
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        bool whole = !HasPicked;
        if (!ImageActions.Copy(Paper.Copy(), Paper.CopyElements())) return;
        if (whole && !Doc.Dirty) { kept = true; ShowDocument(); }
        HintStatus.Text = whole ? T("Copied the picture") : T("Copied the selection");
    }

    void Cut_Click(object sender, RoutedEventArgs e)
    {
        if (HasPicked && ImageActions.Copy(Paper.Copy(), Paper.CopyElements())) Paper.Delete();
    }

    void Paste_Click(object sender, RoutedEventArgs e)
    {
        var at = VisibleCorner();
        if (ImageActions.PasteElements() is { } elements)
        {
            SelectTool(Tool.Move);
            Paper.Paste(elements, at);
        }
        else if (ImageActions.Paste() is { } image)
        {
            SelectTool(Tool.Move);
            Paper.Paste(image, at);
        }
        else if (ImageActions.PasteText() is { } text)
        {
            SelectTool(Tool.Move);
            var mark = new Mark { Tool = Tool.Text, Text = text, Color = Paper.Color1, Font = Paper.Font, Points = [new Point(Math.Round(at.X), Math.Round(at.Y))] };
            // Long lines break at the edge of the paper.
            double room = Math.Max(120, Doc.Width - at.X - 20);
            if (mark.Frame.Width > room) mark.Wrap = room;
            Paper.Paste([new Layer(mark.Describe(), null, mark)], at);
        }
        else HintStatus.Text = T("There is no picture on the clipboard");
    }

    void Crop_Click(object sender, RoutedEventArgs e) => Paper.Crop();
    void Turn_Click(object sender, RoutedEventArgs e) => Paper.Turn(Enum.Parse<Turn>((string)((FrameworkElement)e.OriginalSource).Tag));

    void Resize_Click(object sender, RoutedEventArgs e)
    {
        Paper.Commit();
        var dialog = new ResizeDialog(Doc.Width, Doc.Height) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (dialog.Stretch) Doc.Scale(dialog.PixelWidth, dialog.PixelHeight);
        else Doc.ResizeCanvas(dialog.PixelWidth, dialog.PixelHeight, Paper.Color2);
    }

    async void Text_Click(object sender, RoutedEventArgs e) => await ImageActions.ShowText(Paper.Copy());
    void Search_Click(object sender, RoutedEventArgs e) => ImageActions.SearchWeb(Paper.Copy());
    async void Share_Click(object sender, RoutedEventArgs e) => await ImageActions.Share(Paper.Copy(), this);

    void Pin_Click(object sender, RoutedEventArgs e)
    {
        Paper.Commit();
        App.Current.Pin(IsVideo ? Doc.Still() : new PaintDocument(Doc.Width, Doc.Height, Doc.Layers));
    }
    void Print_Click(object sender, RoutedEventArgs e) => ImageActions.Print(Paper.Copy());

    // ---- Snipping ----------------------------------------------------------------------------------------------

    void Snip_Click(object sender, RoutedEventArgs e) => App.Current.Capture(snip, delay, hideEditors: true, record: video);

    void Menu_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    /// <summary>Adding always takes a picture, even when New is set to record videos.</summary>
    void AddSnip_Click(object sender, RoutedEventArgs e) => App.Current.Capture(snip, delay, hideEditors: true, addTo: this);

    /// <summary>Shows on the buttons what New will do.</summary>
    void ShowSnip()
    {
        // Only straight areas can be recorded.
        if (video && !OverlayWindow.CanRecord(snip)) snip = SnipMode.Rectangle;
        (PhotoButton.IsChecked, VideoButton.IsChecked) = (!video, video);
        if (small)
        {
            Width = video ? 710 : 560;
            Height = video ? 376 : 257;
            ActionLabel.Text = T(video ? "Record" : "Capture");
            Sources.Visibility = QualityButton.Visibility = If(video);
            if (video) UpdateQuality();
            (CameraSource.IsChecked, SoundSource.IsChecked, MicSource.IsChecked) = (RecordChoice.Camera, RecordChoice.Sound, RecordChoice.Microphone);
            if (IsVisible) Dispatcher.BeginInvoke(() => FloatingTools.Constrain(this));
        }
        foreach (var item in ModeButton.ContextMenu.Items.OfType<MenuItem>())
        {
            var mode = Enum.Parse<SnipMode>((string)item.Tag);
            item.IsChecked = mode == snip;
            item.Visibility = If(!video || OverlayWindow.CanRecord(mode));
            if (mode == snip)
            {
                ModeIcon.Text = ((TextBlock)item.Icon).Text;
                MethodName.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Header") { Source = item });
            }
        }
        foreach (var item in DelayButton.ContextMenu.Items.OfType<MenuItem>()) item.IsChecked = (string)item.Tag == delay.ToString();
        NoDelay.Visibility = If(delay == 0);
        DelayText.Visibility = If(delay > 0);
        DelayText.Text = Ltr($"{delay} s");
    }

    void Media_Click(object sender, RoutedEventArgs e)
    {
        video = e.OriginalSource == VideoButton;
        ShowSnip();
    }

    void Mode_Click(object sender, RoutedEventArgs e)
    {
        snip = Enum.Parse<SnipMode>((string)((MenuItem)e.OriginalSource).Tag);
        ShowSnip();
    }

    void Delay_Click(object sender, RoutedEventArgs e)
    {
        delay = int.Parse((string)((MenuItem)e.OriginalSource).Tag);
        ShowSnip();
    }

    // ---- Zoom --------------------------------------------------------------------------------------------------

    void SetZoom(double value)
    {
        BrushRing.Clear();
        zoom = Math.Clamp(value, 0.1, 32);
        double scale = zoom / VisualTreeHelper.GetDpi(this).DpiScaleX;
        Paper.LayoutTransform = new ScaleTransform(scale, scale);
        // Smooth when shrunk, square pixels when enlarged.
        RenderOptions.SetBitmapScalingMode(Paper, zoom < 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        Paper.InvalidateVisual();
        syncing = true;
        ZoomSlider.Value = Math.Log2(zoom);
        syncing = false;
        ZoomText.Text = Percent(zoom);
    }

    /// <summary>Zooms while keeping the spot under the given point of the view where it is.</summary>
    void ZoomAt(Point view, double value)
    {
        var spot = Scroller.TranslatePoint(view, Paper);
        SetZoom(value);
        Scroller.UpdateLayout();
        var moved = Paper.TranslatePoint(spot, Scroller) - view;
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + moved.X);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + moved.Y);
    }

    void ZoomCentre(double value) => ZoomAt(new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2), value);

    double FitZoom => Math.Min((Scroller.ViewportWidth - 96) / Doc.Width, (Scroller.ViewportHeight - 96) / Doc.Height) * VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>Actual size, or smaller when the picture would not fit. Long pages fit in width only and start at the top.</summary>
    void ZoomToShow()
    {
        if (!IsLoaded) return;
        // The timeline may have just taken some of the room.
        UpdateLayout();
        bool page = Doc.Height > Doc.Width * 2.5;
        SetZoom(Math.Min(1, page ? (Scroller.ViewportWidth - 96) / Doc.Width * VisualTreeHelper.GetDpi(this).DpiScaleX : FitZoom));
        Scroller.ScrollToTop();
    }

    void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!syncing) ZoomCentre(Math.Pow(2, ZoomSlider.Value));
    }

    void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomCentre(zoom * 1.25);
    void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomCentre(zoom / 1.25);
    void Actual_Click(object sender, RoutedEventArgs e) => ZoomCentre(1);
    void Fit_Click(object sender, RoutedEventArgs e) => SetZoom(FitZoom);

    internal double BrushDiameter => Paper.LayoutTransform.Value.M11 * (Paper.Tool switch
    {
        Tool.Airbrush => 2 * Imaging.SprayRadius(Paper.StrokeSize),
        Tool.Pencil or Tool.Brush or Tool.Calligraphy or Tool.Highlighter or Tool.Eraser => Paper.StrokeSize,
        _ => 0
    });

    internal bool ResizeStroke(int delta)
    {
        if (Paper.Tool is not (Tool.Pencil or Tool.Brush or Tool.Calligraphy or Tool.Highlighter or Tool.Airbrush or Tool.Eraser or Tool.Shape)) return false;
        SizeSlider.Value = Math.Round(SizeSlider.Value) + Math.Sign(delta);
        return true;
    }

    void Scroller_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control) ZoomAt(e.GetPosition(Scroller), zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2));
        else if (Keyboard.Modifiers == ModifierKeys.Shift) Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
        else if (Keyboard.Modifiers == ModifierKeys.None && Paper.IsMouseOver && ResizeStroke(e.Delta))
            BrushRing.ShowSize(e.GetPosition(BrushRing), Paper.StrokeSize,
                Paper.Tool == Tool.Shape ? Paper.StrokeSize * Paper.LayoutTransform.Value.M11 : BrushDiameter);
        else return;
        e.Handled = true;
    }

    // ---- Keyboard ----------------------------------------------------------------------------------------------

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // They would change a picture that nobody sees.
        if (small) return;
        // Text being typed gets all keys first, except saving.
        bool typing = Keyboard.FocusedElement is TextBoxBase;
        var mods = Keyboard.Modifiers;
        if (typing && !(e.Key == Key.S && mods.HasFlag(ModifierKeys.Control))) return;
        RoutedEventHandler? command = (typing ? null : VideoKey(mods, e.Key)) ?? (mods, e.Key) switch
        {
            (ModifierKeys.Control, Key.N) => New_Click,
            (ModifierKeys.Control, Key.O) => Open_Click,
            (ModifierKeys.Control, Key.S) => Save_Click,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => (_, _) => Save(true),
            (ModifierKeys.Control, Key.P) => Print_Click,
            (ModifierKeys.Control, Key.Z) => Undo_Click,
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => Redo_Click,
            (ModifierKeys.Control, Key.X) => Cut_Click,
            (ModifierKeys.Control, Key.C) => Copy_Click,
            (ModifierKeys.Control, Key.V) => Paste_Click,
            (ModifierKeys.Control, Key.A) when Paper.Tool == Tool.Move && Doc.Layers.Any(l => l.Free) => (_, _) => Paper.PickAll(),
            (ModifierKeys.Control, Key.A) => (_, _) => { SelectTool(Tool.Select); Paper.SelectAll(); },
            (ModifierKeys.Control | ModifierKeys.Shift, Key.X) => Crop_Click,
            (ModifierKeys.Control, Key.D) => DuplicateLayer_Click,
            (ModifierKeys.Control, Key.W) => Resize_Click,
            (ModifierKeys.Control, Key.R) => (_, _) => Paper.Turn(Turn.Right),
            (ModifierKeys.Control, Key.G) => (_, _) => Arrange("Group"),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.G) => (_, _) => Arrange("Ungroup"),
            (ModifierKeys.Control, Key.Up) => (_, _) => Arrange("Up"),
            (ModifierKeys.Control, Key.Down) => (_, _) => Arrange("Down"),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Up) => (_, _) => Arrange("Front"),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Down) => (_, _) => Arrange("Back"),
            (ModifierKeys.None, Key.F2) => (_, _) => Arrange("Rename"),
            (ModifierKeys.Control, Key.T) => Text_Click,
            (ModifierKeys.Control, Key.OemPlus or Key.Add) or (ModifierKeys.Control | ModifierKeys.Shift, Key.OemPlus) => ZoomIn_Click,
            (ModifierKeys.Control, Key.OemMinus or Key.Subtract) => ZoomOut_Click,
            (ModifierKeys.Control, Key.D0 or Key.NumPad0) => Fit_Click,
            (ModifierKeys.Control, Key.D1 or Key.NumPad1) => Actual_Click,
            (ModifierKeys.None or ModifierKeys.Shift, Key.Left or Key.Right or Key.Up or Key.Down) when Paper.IsKeyboardFocused && Paper.Elements.Count > 0 => (_, _) =>
                Paper.Nudge(new Vector(e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0) * (mods == ModifierKeys.Shift ? 10 : 1)),
            (ModifierKeys.None, Key.Delete) when LayerList.IsKeyboardFocusWithin => DeleteLayer_Click,
            (ModifierKeys.None, Key.Delete) => (_, _) => Paper.Delete(),
            (ModifierKeys.None, Key.Escape) => (_, _) => Paper.Cancel(),
            (ModifierKeys.None, Key.Enter) when Paper.HasUncommitted => (_, _) => Paper.Commit(),
            (ModifierKeys.None, Key.X) => Swap_Click,
            (ModifierKeys.None, var key) when ToolKeys.TryGetValue(key, out var tool) && Keyboard.FocusedElement is not ComboBox and not ComboBoxItem => (_, _) => SelectTool(tool),
            _ => null,
        };
        if (command == null) return;
        e.Handled = true;
        command(this, e);
    }
}

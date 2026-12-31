using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipPro;

// Self-check: dotnet run --project tests [folder for UI pictures] [names of single tests]
// Never opens a window: views are laid out and rendered in memory, so a failure cannot cover the desktop.
// The watchdog ends the process even if the UI thread is blocked.
var watchdog = new Timer(_ => { Console.WriteLine("FAILED: timed out"); Environment.Exit(2); }, null, 240_000, Timeout.Infinite);
int exit = 1;
var ui = new Thread(() => { try { exit = Tests.Run(args.FirstOrDefault(a => a.Contains('\\')), args.Where(a => !a.Contains('\\')).ToArray() is { Length: > 0 } names ? names : null); } catch (Exception e) { Console.WriteLine("FAILED: " + e); } });
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
return exit;

static partial class Tests
{
    static string? Shots;

    /// <param name="only">Names of the tests to run, or null for all.</param>
    public static int Run(string? shots, string[]? only)
    {
        Shots = shots;
        Motion.Forced = false;
        // Cards go by themselves only in the test for that.
        Motion.Rest = 600_000;
        // Editors in tests hold unsaved work all the time. Only the test for that notes it.
        Recovery.Every = TimeSpan.FromDays(1);
        // The user's own settings, past snips and unsaved work stay out of it.
        string own = $@"Software\SnipPro self-check {Environment.ProcessId}", folder = Directory.CreateTempSubdirectory("SnipPro").FullName;
        (Lang.SettingsKey, ImageActions.TempFolder, PastSnips.Folder) = (@"HKEY_CURRENT_USER\" + own, Path.Combine(folder, "temp"), Path.Combine(folder, "past"));
        if (only is ["live workflow"] or ["record motion"])
        {
            try { if (only is ["record motion"]) RecordMotion(); else LiveWorkflow(); }
            finally
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(own, false);
                try { Directory.Delete(folder, true); } catch (IOException) { }
            }
            Console.WriteLine($"{checks} live checks, {failures} failed");
            return failures == 0 ? 0 : 1;
        }
        // A plain Application: SnipPro's own App would register the hotkey and tray icon.
        var app = new Application { ThemeMode = ThemeMode.Light, ShutdownMode = ShutdownMode.OnExplicitShutdown, Resources = new ResourceDictionary { Source = new Uri("/SnipPro;component/Styles.xaml", UriKind.Relative) } };
        // Whoever sits here must not be disturbed, and a message would wait for a click forever.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((window, _) =>
        {
            Check(false, $"{window.GetType().Name} \"{((Window)window).Title}\" opened on the desktop");
            ((Window)window).Close();
        }));
        foreach (var (name, test) in new (string, Action)[]
        {
            ("boxes", Boxes), ("unsaved", Unsaved), ("replacing", Replacing), ("toolbars", Toolbars), ("fill", Fill), ("eraser", Eraser), ("marks", Marks), ("shapes", AllShapes),
            ("undo", UndoRedo), ("picture", WholePicture), ("turning", Turning), ("layers", Layers), ("filling", Filling), ("canvas", CanvasPieces), ("elements", Elements),
            ("together", Together), ("groups", Groups), ("order", Order), ("snapping", Snapping), ("guides", Guides), ("panel", Panel), ("start screen", StartScreen), ("snip bar", SnipBar), ("last area", LastArea), ("angles", Angles), ("breaks", LineBreaks), ("areas", Areas), ("edges", CanvasEdges), ("pasting", Pasting), ("instant", Instant), ("handling", Handling), ("numbers", Numbers), ("collage", Collage), ("files", Files), ("projects", Projects), ("overlay", Overlay), ("overlay drawings", OverlayDrawings), ("pieces", Pieces), ("cards", Cards), ("card time", CardTime), ("handed out", HandedOut), ("settings", Settings), ("pins", Pins), ("redact", Redact),
            ("films", Films), ("film document", FilmDocument), ("timeline", TimelineMouse), ("compression", Compression), ("x264", X264Workflow), ("lossless", Lossless), ("video files", VideoFiles), ("video lengths", VideoLengths), ("sound tracks", SoundTracks), ("video projects", VideoProjects), ("recovery", Recovering), ("noted keys", NotedKeys), ("video window", VideoWindow), ("past snips", Past), ("links", Links), ("exact", Exact),
            ("stitching", Stitching), ("ocr", Ocr), ("recording", Recording), ("recording controls", RecordingControls), ("screen source", ScreenSource), ("print key", PrintKey), ("shortcut", ChosenKeys), ("messages", Messages), ("colors", PickedColors), ("tray", Tray), ("translations", Translations), ("store package", StorePackage), ("every text", EveryText), ("languages", Languages), ("fonts", ReadableFonts), ("right to left", RightToLeft),
        })
            try { if (only == null || only.Contains(name)) test(); }
            catch (Exception e) { failures++; Console.WriteLine($"FAILED: {name}: {e.GetType().Name} {e.Message}\n{string.Join("\n", (e.StackTrace ?? "").Split('\n').Where(l => l.Contains("SnipPro")))}"); }

        if (only is ["size probe"]) SizeProbe();
        if (only is ["codec lab"]) CodecLab();
        if (only is ["record presets"]) RecordPresets();
        if (only is ["record rates"]) RecordRates();
        if (only is ["record break"]) RecordBreak();
        if (only is ["encoder probe"]) EncoderProbe();
        if (shots != null)
        {
            Shoot(shots, "light");
            app.ThemeMode = ThemeMode.Dark;
            Shoot(shots, "dark");
            app.ThemeMode = ThemeMode.Light;
            foreach (var code in new[] { "de", "fa", "fr", "ru", "ja" })
            {
                Lang.Use(code);
                Shoot(shots, code);
            }
            Lang.Use("en");
        }
        full?.Dispose();
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(own, false);
        // A window that is still open may hold on to a file.
        try { Directory.Delete(folder, true); } catch (IOException) { }
        Console.WriteLine($"{checks} checks, {failures} failed, on .NET {Environment.Version}");
        return failures == 0 ? 0 : 1;
    }

    static void Toolbars()
    {
        var small = new Rect(0, 0, 1152, 648);
        var pair = OverlayWindow.PlaceBars(new Rect(200, 60, 500, 420), small, new Size(72, 510), new Size(738, 72), 15);
        Check(small.Contains(pair.Tools) && small.Contains(pair.Actions) && !pair.Tools.IntersectsWith(pair.Actions), "tall palette stays visible next to the action row");
        var monitor = new Rect(1920, 0, 1920, 1080);
        var (tools, actions) = (new Size(46, 314), new Size(380, 46));
        foreach (var sel in new[]
        {
            new Rect(2200, 300, 600, 400), monitor, new Rect(3700, 900, 140, 180), new Rect(1920, 0, 20, 20), new Rect(3830, 1070, 10, 10),
            new Rect(1920, 1060, 1920, 20), new Rect(1920, 0, 1920, 30), new Rect(3820, 0, 20, 1080), new Rect(2500, 0, 300, 1080), new Rect(0, 0, 3840, 1080),
        })
        {
            var (t, a) = OverlayWindow.PlaceBars(sel, monitor, tools, actions, 8);
            Check(monitor.Contains(t) && monitor.Contains(a), $"bars stay on the monitor for {sel}: {t} {a}");
            Check(!t.IntersectsWith(a), $"bars do not overlap for {sel}: {t} {a}");
        }
    }

    static void CanvasPieces()
    {
        var paper = new CanvasView { Doc = new PaintDocument(Imaging.Render(60, 40, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 60, 40)); Square(5, Colors.Red).Draw(dc); })) };
        var doc = paper.Doc;
        var stamp = Imaging.Render(20, 10, dc => dc.DrawRectangle(Brushes.Blue, null, new Rect(0, 0, 20, 10)));
        paper.Paste(stamp, new Point(30, 20));
        Same((doc.Layers.Count, paper.Element?.Image != null), (2, true), "a pasted picture is a picked layer");
        paper.Turn(Turn.Right);
        Same((paper.SelectionBox.Size, doc.Width), (new Size(10, 20), 60), "the pasted piece turns, not the picture");
        doc.Undo(); doc.Undo();
        Check(!doc.Dirty, "undone");
        paper.Paste(Imaging.Scale(stamp, 100, 80), new Point(0, 0));
        Same((doc.Width, doc.Height), (100, 80), "paper grows for a bigger picture");
        doc.Undo();
        Same((doc.Width, doc.Dirty), (60, false), "in one undo step");

        // Select an area and drag it.
        paper.Tool = Tool.Select;
        paper.Press(new Point(2, 2)); paper.MoveTo(new Point(20, 20)); paper.Release();
        Same(paper.SelectionBox, new Rect(2, 2, 18, 18), "area selected");
        paper.Press(new Point(10, 10)); paper.MoveTo(new Point(40, 20)); paper.Release();
        Same((At(doc.Flatten(), 8, 8), At(doc.Flatten(), 38, 18), doc.Layers.Count), (White, Red, 2), "a dragged area leaves paper behind and becomes a layer");
        doc.Undo();
        Same((At(doc.Flatten(), 8, 8), doc.Dirty), (Red, false), "in one undo step");
        paper.SelectAll();
        paper.Delete();
        Same(At(doc.Flatten(), 8, 8), White, "deleted to Color 2");
        doc.Undo();

        // The eraser takes what it touches.
        doc.Add(Square(30, Colors.Blue));
        paper.Tool = Tool.Eraser;
        paper.StrokeSize = 6;
        paper.Press(new Point(35, 35)); paper.Release();
        Same((doc.Layers[1].Mark!.Image != null, At(doc.Flatten(), 35, 35), At(doc.Flatten(), 31, 31)), (true, White, Blue), "erasing a shape leaves a piece with a hole");
        paper.Tool = Tool.Move;
        paper.Press(new Point(31, 31)); paper.MoveTo(new Point(21, 21)); paper.Release();
        Same((At(doc.Flatten(), 21, 21), At(doc.Flatten(), 31, 31), doc.Layers.Count), (Blue, White, 2), "that can still be picked and moved");
        Same(doc.Layers[1].Mark!.Bounds, new Rect(20, 20, 10, 10), "as one piece");
        paper.Tool = Tool.Eraser;
        paper.StrokeSize = 40;
        paper.Press(new Point(25, 25)); paper.Release();
        Same(doc.Layers.Count, 1, "erasing all of it removes the layer");
        paper.StrokeSize = 6;
        doc.Undo(); doc.Undo(); doc.Undo();
        Same(doc.Layers[1].Mark!.Tool, Tool.Shape, "undo brings the shape back");
        paper.Press(new Point(10, 10)); paper.Release();
        Same((doc.Layers[1].Mark != null, At(doc.Flatten(), 10, 10)), (true, White), "erasing beside it works on the background");

        doc.SetVisible(0, false);
        paper.Tool = Tool.Select;
        paper.SelectAll();
        doc.ActiveIndex = 0;
        string? hint = null;
        paper.Hint += t => hint = t;
        paper.Delete();
        Check(hint != null, "a hidden layer can't be changed by accident");
    }

    /// <summary>Everything drawn stays an element that can be picked and changed later.</summary>
    static void Elements()
    {
        var paper = new CanvasView { Doc = PaintDocument.Blank(300, 200), Color1 = Colors.Red, StrokeSize = 4 };
        var doc = paper.Doc;
        void Drag(params Point[] path) { paper.Press(path[0]); foreach (var p in path.Skip(1)) paper.MoveTo(p); paper.Release(); }

        paper.Tool = Tool.Brush;
        Drag(new(20, 20), new(60, 20), new(100, 20));
        paper.Tool = Tool.Shape;
        Drag(new(20, 50), new(120, 150));
        paper.Shape = ShapeKind.Arrow;
        Drag(new(150, 50), new(250, 50));
        Drag(new(40, 70), new(80, 110));
        Same(string.Join(", ", doc.Layers.Select(l => l.Name)), "Background, Brush, Rectangle, Arrow, Arrow (2)", "each drawing is its own layer, also inside another shape");

        paper.Tool = Tool.Move;
        Drag(new(20, 100), new(30, 110));
        Same((doc.ActiveIndex, doc.Layers[2].Mark!.Bounds), (2, new Rect(30, 60, 100, 100)), "a rectangle is grabbed by its outline and moved");
        Drag(new(130, 160), new(150, 180));
        Same(doc.Layers[2].Mark!.Bounds, new Rect(30, 60, 120, 120), "and resized by its corner");
        paper.Color1 = Colors.Blue;
        paper.ApplyStyle();
        Same((doc.Layers[2].Mark!.Color, doc.Layers[1].Mark!.Color), (Colors.Blue, Colors.Red), "only the picked element changes colour");
        paper.Press(new Point(60, 21)); paper.Release();
        Same((doc.ActiveIndex, doc.CanUndo), (1, true), "a click picks the brush stroke");
        paper.Press(new Point(200, 150)); paper.Release();
        Check(paper.Element == null, "a click on empty paper unpicks");
        paper.Press(new Point(200, 50)); paper.Release();
        paper.Delete();
        Same(doc.Layers.Count, 4, "Delete removes the picked element");
        doc.Undo();
        Same(doc.Layers.Count, 5, "and undo brings it back");
        doc.Undo(); doc.Undo(); doc.Undo();
        Same((doc.Layers[2].Mark!.Bounds, doc.Layers[2].Mark!.Color), (new Rect(20, 50, 100, 100), Colors.Red), "colour, size and place undo one by one");

        paper.Tool = Tool.Shape;
        paper.Shape = ShapeKind.Polygon;
        Drag(new(160, 100), new(220, 100));
        paper.Press(new Point(220, 160)); paper.Release();
        Check(paper.IsDrawing, "a polygon goes on with every click");
        paper.Press(new Point(161, 101)); paper.Release();
        Same((paper.IsDrawing, doc.Active.Name, doc.Active.Mark!.Closed), (false, "Polygon", true), "until the first corner is clicked");
        paper.Tool = Tool.Airbrush;
        Drag(new(250, 150), new(260, 160));
        Same((doc.Active.Name, doc.Active.Mark?.Image != null), ("Airbrush", true), "airbrush makes an element too");

        paper.Tool = Tool.Select;
        Drag(new(20, 120), new(60, 180));
        doc.ActiveIndex = 0;
        paper.TrimLayer();
        Same(doc.Layers[0].Mark!.Bounds.Size, new Size(40, 60), "one layer can be cropped alone");
    }

    static CanvasView Board(params Rect[] boxes)
    {
        var paper = new CanvasView { Doc = PaintDocument.Blank(400, 300), Tool = Tool.Move };
        paper.Doc.AddFirst(boxes.Select((b, i) => ($"box {i + 1}", new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Outline = false, Fill = OverlayWindow.QuickColors[i], Color = OverlayWindow.QuickColors[i], Size = i + 1, Points = [b.TopLeft, b.BottomRight] })));
        return paper;
    }

    static void Click(CanvasView paper, double x, double y, System.Windows.Input.ModifierKeys keys = default) { paper.Press(new Point(x, y), keys: keys); paper.Release(); }
    static void Move(CanvasView paper, Point from, Point to, System.Windows.Input.ModifierKeys keys = default, bool shift = false, bool free = false) { paper.Press(from, keys: keys); paper.MoveTo(to, shift, free); paper.Release(); }
    static string Picks(CanvasView paper) => string.Join(" ", paper.Elements.Select(e => e.Index));
    static string Boxes(CanvasView paper) => string.Join(" ", paper.Doc.Marks.Select(m => $"{m.Bounds.X},{m.Bounds.Y}"));
    const System.Windows.Input.ModifierKeys Shift = System.Windows.Input.ModifierKeys.Shift, Ctrl = System.Windows.Input.ModifierKeys.Control, Alt = System.Windows.Input.ModifierKeys.Alt;

    /// <summary>Several elements at once.</summary>
    static void Together()
    {
        var paper = Board(new Rect(20, 20, 40, 40), new Rect(100, 20, 40, 40), new Rect(200, 100, 60, 40));
        var doc = paper.Doc;
        Click(paper, 30, 30); Click(paper, 110, 30, Shift);
        Same(Picks(paper), "1 2", "Shift-click adds");
        Click(paper, 110, 30, Ctrl);
        Same(Picks(paper), "1", "Ctrl-click on a picked one takes it out");
        Move(paper, new Point(5, 5), new Point(150, 70));
        Same(Picks(paper), "1 2", "a frame picks what it touches");
        Check(!doc.Dirty && !doc.CanUndo, "picking is not a change");
        Move(paper, new Point(110, 30), new Point(120, 45));
        Same(Boxes(paper), "30,35 110,35 200,100", "both move");
        Same(Picks(paper), "1 2", "and stay picked");
        doc.Undo();
        Same((Boxes(paper), doc.Dirty, Picks(paper)), ("20,20 100,20 200,100", false, "1 2"), "in one undo step");

        paper.Color1 = Colors.Teal;
        paper.ApplyStyle(m => m.Color = paper.Color1, "color");
        Same((doc.Layers[1].Mark!.Color, doc.Layers[2].Mark!.Color, doc.Layers[1].Mark!.Size, doc.Layers[2].Mark!.Size, doc.Layers[3].Mark!.Color == Colors.Teal), (Colors.Teal, Colors.Teal, 1.0, 2.0, false), "one property changes, the rest stays different");
        doc.Undo();
        paper.Nudge(new Vector(1, 0)); paper.Nudge(new Vector(1, 0));
        Same(Boxes(paper), "22,20 102,20 200,100", "arrow keys move both");
        doc.Undo();
        Check(!doc.Dirty, "as one undo step");

        // The shared frame runs from 20,20 to 140,60.
        Move(paper, new Point(140, 60), new Point(260, 100));
        Same((doc.Layers[1].Mark!.Bounds, doc.Layers[2].Mark!.Bounds), (new Rect(20, 20, 80, 80), new Rect(180, 20, 80, 80)), "a corner scales all of them together");
        Same(doc.Layers[2].Mark!.Size, 4.0, "with their lines");
        doc.Undo();
        paper.Turn(Turn.Right);
        Same((doc.Layers[1].Mark!.Bounds, doc.Layers[2].Mark!.Bounds), (new Rect(60, -20, 40, 40), new Rect(60, 60, 40, 40)), "they turn around their common middle");
        doc.Undo();
        Same((paper.Copy().PixelWidth, paper.Copy().PixelHeight), (120, 40), "both are copied");
        paper.Duplicate();
        Same((doc.Layers.Count, Picks(paper), Boxes(paper)), (6, "3 4", "20,20 100,20 36,36 116,36 200,100"), "duplicates lie above the originals and are picked");
        paper.Delete();
        Same(doc.Layers.Count, 4, "both are deleted");
        doc.Undo(); doc.Undo();
        Check(!doc.Dirty, "each in one step");

        Click(paper, 210, 110);
        Move(paper, new Point(210, 110), new Point(230, 160), Alt);
        Same((doc.Layers.Count, Boxes(paper)), (5, "20,20 100,20 200,100 220,150"), "Alt drags a copy");
        doc.Undo();
        Check(!doc.Dirty, "in one undo step");
        Click(paper, 210, 110);
        paper.Press(new Point(210, 110), keys: Alt); paper.MoveTo(new Point(230, 160)); paper.Cancel();
        Same(doc.Layers.Count, 4, "Esc drops the copy again");

        doc.SetLocked([1], true);
        Click(paper, 30, 30);
        Same(Picks(paper), "", "a locked element is not picked on the paper");
        paper.Pick([1, 2]);
        paper.Nudge(new Vector(5, 0));
        Same(Boxes(paper), "20,20 105,20 200,100", "nor moved with others");
        string? hint = null;
        paper.Hint += t => hint = t;
        paper.Pick(1);
        paper.Delete();
        Same((doc.Layers.Count, hint), (4, "“box 1” is locked. Unlock it first."), "nor deleted");
    }

    static void Groups()
    {
        var paper = Board(new Rect(20, 20, 40, 40), new Rect(100, 20, 40, 40), new Rect(200, 100, 60, 40), new Rect(300, 200, 40, 40));
        var doc = paper.Doc;
        string Shape() => string.Join(" ", doc.Layers.Select(l => $"{l.Name.Replace("box ", "")}{(l.Group == null ? "" : ":" + l.Group)}"));
        // A group must never be torn apart, whatever is done to the layers.
        void Whole(string what) => Check(doc.Layers.Where((l, i) => l.Group != null && (i == 0 || doc.Layers[i - 1].Group != l.Group)).Select(l => l.Group).ToList() is var starts && starts.Distinct().Count() == starts.Count, $"{what}: {Shape()}");
        paper.Pick([1, 3]);
        doc.Group();
        Same(Shape(), "Background 2 1:Group 3:Group 4", "grouped layers move next to each other");
        paper.Pick([]);
        Click(paper, 5, 5);
        Click(paper, 30, 30);
        Same(Picks(paper), "2 3", "a click picks the group");
        Move(paper, new Point(30, 30), new Point(30, 50));
        Same(Boxes(paper), "100,20 20,40 200,120 300,200", "which moves as one");
        doc.Undo();
        Click(paper, 30, 30);
        Same(Picks(paper), "2", "a second click picks the member");
        Click(paper, 210, 110, Shift);
        Same(Picks(paper), "2 3", "adding a member adds its group");
        doc.Undo();
        Same(Shape(), "Background 1 2 3 4", "grouping is one undo step");
        doc.Redo();

        doc.RenameGroup("Group", "Header");
        Same(Shape(), "Background 2 1:Header 3:Header 4", "renamed group");
        doc.Select([1, 4]); doc.Group();
        doc.RenameGroup("Group", "Header");
        Same(Shape(), "Background 1:Header 3:Header 2:Header (2) 4:Header (2)", "two groups never share a name");
        doc.Rename(1, "  Logo ");
        Same((doc.Layers[1].Name, doc.Layers[1].Named), ("Logo", true), "renamed layer");
        doc.Rename(1, " ");
        Same(doc.Layers[1].Name, "Logo", "an empty name changes nothing");

        doc.Select([1, 2]); doc.DuplicateLayer();
        Same(Shape(), "Background Logo:Header 3:Header Logo (2):Header (3) 3 (2):Header (3) 2:Header (2) 4:Header (2)", "a copied group is a group of its own");
        doc.Undo();
        doc.ActiveIndex = 1; doc.DuplicateLayer();
        Same(Shape(), "Background Logo:Header Logo (2):Header 3:Header 2:Header (2) 4:Header (2)", "a copied member stays inside");
        doc.Undo();
        doc.ActiveIndex = 1; doc.AddLayer(); Whole("empty layer"); doc.Undo();
        doc.Select([1, 3]); doc.DuplicateLayer(); Whole("copies from two groups"); doc.Undo();
        doc.Select([1, 3]); doc.MergeDown(); Whole("merged from two groups"); doc.Undo();
        doc.Select([2, 3]); doc.MoveLayer(1); Whole("moved from two groups"); doc.Undo();
        doc.Select([2]); doc.Ungroup();
        Same(Shape(), "Background Logo 3 2:Header (2) 4:Header (2)", "ungrouped");
        paper.Color1 = Colors.Red;
        doc.Fill(new Point(5, 5), Colors.Red, 0); Whole("filled background");

        // Units: a whole group is one thing to line up, a member of it alone is not.
        paper = Board(new Rect(20, 20, 40, 40), new Rect(100, 50, 40, 40), new Rect(201, 100, 60, 40));
        doc = paper.Doc;
        paper.Pick([1, 2]); doc.Group();
        paper.Pick([1, 2, 3]);
        paper.Align(Side.Left);
        Same(Boxes(paper), "20,20 100,50 20,100", "the group keeps its shape");
        paper.Pick([1, 2]);
        paper.Align(Side.Right);
        Same(Boxes(paper), "280,20 360,50 20,100", "a single group goes to the edge of the picture");
    }

    static void Order()
    {
        var paper = Board(new Rect(0, 0, 9, 9), new Rect(20, 0, 9, 9), new Rect(40, 0, 9, 9), new Rect(60, 0, 9, 9), new Rect(80, 0, 9, 9));
        var doc = paper.Doc;
        string Shape() => string.Concat(doc.Layers.Skip(1).Select(l => l.Group == null ? l.Name[4..] : $"({l.Name[4..]})"));
        doc.Select([2, 3]); doc.Group();
        Same(Shape(), "1(2)(3)45", "a group in the middle");
        doc.ActiveIndex = 1; doc.MoveLayer(1);
        Same(Shape(), "(2)(3)145", "a layer steps over a whole group");
        doc.MoveLayer(-1);
        Same(Shape(), "1(2)(3)45", "and back");
        doc.Select([2, 3]); doc.MoveLayer(1);
        Same(Shape(), "14(2)(3)5", "a group moves as one");
        doc.ActiveIndex = 3; doc.MoveLayer(1);
        Same(Shape(), "14(3)(2)5", "a member moves inside its group");
        doc.MoveLayer(1);
        Same(Shape(), "14(3)25", "and leaves it at the edge");
        doc.Select([1, 5]); doc.MoveToEnd(top: true);
        Same((Shape(), string.Join(" ", doc.Selection)), ("4(3)215", "4 5"), "several go to the front and keep their order");
        doc.MoveToEnd(top: false);
        Same((Shape(), doc.Layers[0].Paper), ("154(3)2", true), "or to the back, above the background");
        doc.ActiveIndex = 5; doc.MoveTo(5, doc.Layers[4].Group);
        Same(Shape(), "154(3)(2)", "dropped into a group");
        Same(doc.Active.Name, "box 2", "the moved layer stays active");
        for (int i = 0; i < 8; i++) doc.Undo();
        Same(Shape(), "1(2)(3)45", "every move is one undo step");

        paper = Board(new Rect(10, 0, 20, 20), new Rect(41, 0, 20, 20), new Rect(200, 0, 31, 20), new Rect(100, 0, 20, 20));
        paper.Pick([1, 2, 3, 4]);
        paper.Distribute(vertical: false);
        // 221 px from end to end, 91 px of boxes: three spaces of 43.33 px.
        Same(Boxes(paper), "10,0 73,0 200,0 137,0", "equal spaces, on whole pixels");
        paper.Doc.Undo();
        paper.Align(Side.Middle);
        Check(!paper.Doc.Dirty, "nothing to do is no undo step");
        paper.Pick(1);
        paper.Align(Side.Center);
        Same(paper.Doc.Layers[1].Mark!.Bounds.X, 190.0, "one element is centred on the picture");
        paper.Place(x: 5, width: 40);
        Same(paper.SelectionBox, new Rect(5, 0, 40, 20), "a shape can be stretched by numbers");
        paper.Pick([1, 2]);
        paper.Place(width: 112);
        Same(paper.SelectionBox, new Rect(5, 0, 112, 40), "several keep their proportions");
    }

    static void Snapping()
    {
        var paper = Board(new Rect(50, 50, 40, 40), new Rect(200, 150, 61, 41));
        paper.Aids = Aids.All;
        var doc = paper.Doc;
        Rect Drag(double x, double y, bool shift = false, bool free = false) { Move(paper, new Point(210, 160), new Point(210 + x, 160 + y), shift: shift, free: free); var box = doc.Layers[2].Mark!.Bounds; doc.Undo(); return box; }
        Same(Drag(-147, 0).X, 50.0, "left edge to left edge");
        Same(Drag(-106, 0).X, 90.0, "left edge to right edge");
        Same(Drag(-106, 0, free: true).X, 94.0, "Ctrl keeps it free");
        Same(Drag(0, -147).Y, 0.0, "top edge of the picture");
        Same(Drag(-34, -24).TopLeft, new Point(170, 130), "middle of the picture, on whole pixels though the box is odd");
        Same(Drag(-147, -30, shift: true), new Rect(50, 150, 61, 41), "Shift keeps the direction");
        Same(Drag(20, 13).TopLeft, new Point(220, 163), "nothing near, nothing happens");
        paper.Aids = Aids.All & ~Aids.SnapToObjects;
        Same(Drag(-147, 0).X, 53.0, "smart guides off");
        paper.Aids = Aids.All;

        // Two boxes 30 px apart: the third snaps to the same space behind them.
        var row = new Snapper([new Rect(0, 0, 20, 20), new Rect(50, 4, 20, 20)], [], [], new Size(400, 300), 6);
        var (by, lines) = row.Move(new Rect(103, 9, 10, 9));
        Same((by.X, lines.Count(l => l.Gap)), (-3.0, 2), "equal spaces in a row");
        Same(row.Move(new Rect(28, 8, 10, 9)).By.X, 2.0, "or in the middle between two");

        Click(paper, 210, 160);
        paper.Press(new Point(261, 191)); paper.MoveTo(new Point(396, 250)); paper.Release();
        Same(doc.Layers[2].Mark!.Bounds, new Rect(200, 150, 200, 100), "a dragged corner snaps to the edge of the picture");
        doc.Undo();
        paper.Tool = Tool.Shape;
        paper.Press(new Point(92, 53)); paper.MoveTo(new Point(197, 120)); paper.Release();
        Same(doc.Active.Mark!.Bounds, new Rect(90, 50, 110, 70), "new shapes snap too");

        doc.Undo();
        paper.Tool = Tool.Move;
        paper.Cancel();
        Move(paper, new Point(407, 307), new Point(265, 194));
        Same((doc.Width, doc.Height), (261, 191), "the corner of the paper snaps to the elements on it");
        doc.Undo();
        Move(paper, new Point(407, 150), new Point(265, 100));
        Same((doc.Width, doc.Height), (261, 300), "its right edge too, and the height stays");
        doc.Undo();
        Move(paper, new Point(407, 150), new Point(265, 100), free: true);
        Same(doc.Width, 258, "not with Ctrl");
        doc.Undo();

        // A placed picture must stay exactly as sharp as it was.
        var noise = Noise(31, 21);
        paper = new CanvasView { Doc = PaintDocument.Blank(200, 100), Tool = Tool.Move, Aids = Aids.All };
        paper.Paste(noise, new Point(10, 10));
        Move(paper, new Point(20, 20), new Point(20 + 73, 20 + 28));
        var at = paper.Doc.Active.Mark!.Bounds.TopLeft;
        Check(Imaging.Pixels(Imaging.Crop(paper.Doc.Flatten(), new Int32Rect((int)at.X, (int)at.Y, 31, 21))).SequenceEqual(Imaging.Pixels(noise)), $"a snapped picture is unchanged, pixel for pixel, at {at}");
        paper.Align(Side.Center); paper.Align(Side.Middle);
        at = paper.Doc.Active.Mark!.Bounds.TopLeft;
        Check(Imaging.Pixels(Imaging.Crop(paper.Doc.Flatten(), new Int32Rect((int)at.X, (int)at.Y, 31, 21))).SequenceEqual(Imaging.Pixels(noise)), $"and a centred one, at {at}");
    }

    static void Guides()
    {
        var paper = Board(new Rect(50, 50, 40, 40));
        paper.Aids = Aids.All;
        var doc = paper.Doc;
        string Lines() => string.Join(" ", doc.Guides.Select(g => (g.Vertical ? "x" : "y") + g.At).Order());
        void Pull(bool vertical, Point to) { paper.PullGuide(vertical); paper.MoveTo(new Point(1, 1)); paper.MoveTo(to); paper.Release(); }
        var clean = Imaging.Pixels(doc.Flatten());
        Pull(true, new Point(120, 30)); Pull(false, new Point(30, 130)); Pull(true, new Point(88, 10));
        Same(Lines(), "x120 x90 y130", "pulled out of the rulers, the last one to the edge of the box");
        Pull(true, new Point(-9, 10));
        Same(Lines(), "x120 x90 y130", "dropped beside the paper it is not added");
        Check(Imaging.Pixels(doc.Flatten()).SequenceEqual(clean), "guides are never part of the picture");
        Move(paper, new Point(60, 60), new Point(93, 60));
        Same(doc.Layers[1].Mark!.Bounds.X, 80.0, "a box snaps to a guide with its right edge");
        doc.Undo();
        Move(paper, new Point(120, 200), new Point(140, 210));
        Same(Lines(), "x140 x90 y130", "a guide can be moved");
        doc.Undo();
        Same(Lines(), "x120 x90 y130", "and that undone");
        Move(paper, new Point(120, 200), new Point(500, 210));
        Same(Lines(), "x90 y130", "or thrown out");
        doc.Undo();

        doc.Turn(Turn.Right);
        Same((Lines(), doc.Width), ("x170 y120 y90", 300), "guides turn with the picture");
        doc.Turn(Turn.Left);
        Same(Lines(), "x120 x90 y130", "and back");
        doc.Crop(new Int32Rect(100, 100, 100, 100));
        Same(Lines(), "x20 y30", "cropping moves them and drops those outside");
        string path = Path.Combine(Path.GetTempPath(), $"SnipPro check {Guid.NewGuid():N}.snippro");
        try
        {
            doc.Undo();
            doc.Add(Square(5, Colors.Red)); doc.Select([1, 2]); doc.Group(); doc.RenameGroup("Group", "Köpfe"); doc.Rename(1, "Pfeil"); doc.SetLocked([2], true);
            ProjectFile.Save(doc, path);
            var back = ProjectFile.Load(path);
            Same(string.Join("|", back.Layers.Select(l => $"{l.Name},{l.Group},{l.Locked},{l.Named}")), "Background,,False,False|Pfeil,Köpfe,False,True|Rectangle,Köpfe,True,False", "groups, names and locks are saved");
            Same(string.Join(" ", back.Guides.Select(g => (g.Vertical ? "x" : "y") + g.At).Order()), Lines(), "guides too");
            Same((back.Dirty, back.Selection.Count), (false, 1), "nothing extra is picked");
        }
        finally { File.Delete(path); }
    }

    static bool Near(Point a, Point b, double reach = 0.01) => (a - b).Length <= reach;
    static bool Near(Rect a, Rect b, double reach) => Near(a.TopLeft, b.TopLeft, reach) && Near(a.BottomRight, b.BottomRight, reach);

    /// <summary>Elements turned by any angle.</summary>
    static void Angles()
    {
        Point Grip(Mark m, int handle) => Mark.Spin(Box.Handles(m.Frame).ElementAt(handle), m.Angle, Mark.Middle(m.Frame));
        Rect Ink(Mark m) => Imaging.Trim(Imaging.Render(300, 300, m.Draw)) is { } ink ? new Rect(ink.At, new Size(ink.Image.PixelWidth, ink.Image.PixelHeight)) : Rect.Empty;
        Same(Mark.Spin(new Point(10, 0), 90, default), new Point(0, 10), "clockwise");
        var bar = new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Outline = false, Fill = Colors.Red, Points = [new(100, 130), new(200, 170)] };
        var picture = Mark.Picture(Noise(90, 50), new Point(100, 120));
        var text = new Mark { Tool = Tool.Text, Text = "Turned text", Font = new TextStyle("Segoe UI", 24), Points = [new(80, 120)] };
        var star = bar.With(m => (m.Shape, m.Turns) = (ShapeKind.Star5, 1));

        foreach (var (mark, name) in new[] { (bar, "bar"), (picture, "picture"), (text, "text"), (star, "star") })
        {
            Check(Imaging.Pixels(Imaging.Render(300, 300, mark.Rotated(90, Mark.Middle(mark.Frame)).Settled().Draw)).SequenceEqual(Imaging.Pixels(Imaging.Render(300, 300, mark.Turned(Turn.Right).Draw))), $"{name}: a quarter turn by hand is the exact one");
            foreach (double angle in new[] { 17.0, 45, 133, 300 })
            {
                var turned = mark.Rotated(angle, Mark.Middle(mark.Frame));
                Same(turned.Angle, angle, $"{name}: angle");
                Check(Near(Mark.Middle(turned.Frame), Mark.Middle(mark.Frame)), $"{name}: turned on the spot");
                Check(Rect.Inflate(turned.Bounds, 1.5, 1.5).Contains(Ink(turned)), $"{name} at {angle}°: drawn {Ink(turned)} inside {turned.Bounds}");
                if (name is "bar" or "picture") Check(Near(Ink(turned), turned.Bounds, 3), $"{name} at {angle}°: drawn {Ink(turned)}, box {turned.Bounds}");
                for (int handle = 0; handle < 8; handle++)
                {
                    var at = Grip(turned, handle);
                    bool offered = name != "text" || handle % 2 == 0 || handle % 4 == 3;
                    Same(turned.HandleAt(at, 1), offered ? handle : -1, $"{name} at {angle}°: grip {handle} is where it is drawn");
                    if (!offered) continue;
                    var sized = turned.DragHandle(handle, new Vector(9, 6), false);
                    // The scaled font and the lines of a text make its box a little different from the one asked for.
                    int fixedGrip = name == "text" && handle % 2 == 1 ? handle == 3 ? 0 : 2 : (handle + 4) % 8;
                    Check(Near(Grip(sized, fixedGrip), Grip(turned, fixedGrip), name == "text" ? 4 : 0.01), $"{name} at {angle}°: pulling grip {handle} holds the other side: {Grip(turned, fixedGrip)} became {Grip(sized, fixedGrip)}");
                }
                var knob = Mark.Spin(new Point(mark.Frame.X + mark.Frame.Width / 2, mark.Frame.Y - 26), angle, Mark.Middle(mark.Frame));
                Same(turned.HandleAt(knob, 1), Box.Knob, $"{name} at {angle}°: the knob");
                // Turning and flipping the whole picture takes a turned element along.
                foreach (var turn in Enum.GetValues<Turn>())
                {
                    var middle = Mark.Middle(turned.Turned(turn, 300, 300).Frame);
                    var wanted = turn switch { Turn.Right => new Point(300 - 145, 0), _ => default };
                    var doc = new PaintDocument(300, 300, [new Layer("a", null, turned)]);
                    var before = Imaging.Transform(doc.Flatten(), turn switch { Turn.Left => new RotateTransform(270), Turn.Right => new RotateTransform(90), Turn.FlipHorizontal => new ScaleTransform(-1, 1), _ => new ScaleTransform(1, -1) });
                    doc.Turn(turn);
                    double off = Imaging.Pixels(before).Zip(Imaging.Pixels(doc.Flatten()), (a, b) => Math.Abs((a >>> 24) - (b >>> 24))).Average();
                    Check(off < 1.2, $"{name} at {angle}°, {turn}: differs by {off:0.00}");
                }
            }
            var big = mark.Rotated(30, Mark.Middle(mark.Frame));
            var twice = big.Scaled(2, 2);
            Check(Near(Mark.Middle(twice.Frame), new Point(Mark.Middle(big.Frame).X * 2, Mark.Middle(big.Frame).Y * 2), 1) && Math.Abs(twice.Frame.Width - big.Frame.Width * 2) < 3, $"{name}: scaled {big.Frame} to {twice.Frame}");
        }
        var slanted = text.Rotated(30, Mark.Middle(text.Frame));
        Check(Near(slanted.Edited(m => m.Text += " that goes on").Corner, slanted.Corner), "a turned text grows away from its first letter");
        Check(!bar.Rotated(45, new Point(150, 150)).Hit(new Point(104, 150), 0) && bar.Rotated(45, new Point(150, 150)).Hit(new Point(180, 180), 0), "it is grabbed where it is seen");
        var smooth = Imaging.Pixels(Imaging.Render(300, 300, bar.Rotated(20, new Point(150, 150)).Draw));
        var stripes = Mark.Picture(Imaging.Render(80, 80, dc => { for (int i = 0; i < 80; i += 8) dc.DrawRectangle(i % 16 == 0 ? Brushes.Black : Brushes.White, null, new Rect(i, 0, 8, 80)); }), new Point(100, 100));
        Check(Imaging.Pixels(Imaging.Render(300, 300, stripes.Rotated(20, new Point(140, 140)).Draw)).Count(p => (p >>> 24) == 255 && (p & 255) is > 30 and < 225) > 300, "a turned picture is smooth, not jagged");
        var dot = Mark.Dot("1", new Point(100, 100), 30, Colors.Red, 1, 1);
        Same((dot.Rotated(90, new Point(100, 150)).Frame, dot.Rotated(90, new Point(100, 150)).Angle), (new Rect(135, 135, 30, 30), 0.0), "a dot goes round, its label stays upright");
        var line = bar.With(m => m.Shape = ShapeKind.Line);
        Check(Near(line.Rotated(90, new Point(100, 130)).Points[1], new Point(60, 230)) && line.HandleAt(new Point(150, 104), 1) == -1, "a line turns its ends and needs no knob");

        double Turning(double angle, bool steps = false, bool free = false, double start = 0) => Box.Turning(default, new Point(0, -50), Mark.Spin(new Point(0, -50), angle, default), start, steps, free);
        Same((Turning(20.3), Turning(43), Turning(92), Turning(-46), Turning(22, steps: true), Turning(44.26, free: true), Turning(30, start: 17)), (20.0, 45.0, 90.0, -45.0, 15.0, 44.3, 28.0), "it halts at every 45°, Shift makes steps, Ctrl is free");
    }

    /// <summary>The part of a white picture that is not white.</summary>
    static Rect Ink(BitmapSource picture)
    {
        var pixels = Imaging.Pixels(picture);
        var dark = Enumerable.Range(0, pixels.Length).Where(i => pixels[i] != White).Select(i => (X: i % picture.PixelWidth, Y: i / picture.PixelWidth)).ToList();
        return dark.Count == 0 ? Rect.Empty : new Rect(new Point(dark.Min(p => p.X), dark.Min(p => p.Y)), new Point(dark.Max(p => p.X) + 1, dark.Max(p => p.Y) + 1));
    }

    /// <summary>What is typed has to break its lines where the finished text will.</summary>
    static void LineBreaks()
    {
        var paper = new CanvasView { Doc = PaintDocument.Blank(900, 700) };
        foreach (var text in new[] { "The quick brown fox jumps over the lazy dog, twice in a row.", "Donaudampfschifffahrtsgesellschaft und noch ein paar kürzere Wörter", "این یک متن آزمایشی فارسی است که باید در چند خط نوشته شود.", "一段没有空格的中文文字也必须在同一个位置换行才行" })
            foreach (double width in new[] { 120.0, 200, 333 })
            {
                var mark = new Mark { Tool = Tool.Text, Text = text, Wrap = width, Font = new TextStyle("Segoe UI", 22), Points = [new(20, 20)] };
                var entry = new TextEntry(paper, mark, 1, _ => { });
                LayOut(paper, new Size(900, 700));
                double line = mark.With(m => (m.Text, m.Wrap) = ("A", null)).Frame.Height;
                Same(mark.Frame.Width, width, "the box is as wide as asked for");
                Check(entry.Input.LineCount > 1 && Math.Abs(entry.Input.ActualHeight - 2 - mark.Frame.Height) < 3, $"{width} px, \"{text}\": typed {entry.Input.ActualHeight - 2:0.#} high in {entry.Input.LineCount} lines, drawn {mark.Frame.Height:0.#} ({mark.Frame.Height / line:0.#} lines)");
                int end = entry.Input.GetLineText(0).TrimEnd().Length;
                if (text[0] < 256) Check(Math.Abs(entry.Input.GetRectFromCharacterIndex(end - 1, true).X - 3 - mark.With(m => (m.Text, m.Wrap) = (text[..end], null)).Frame.Width) < 1.5, $"{width} px, \"{text}\": the first line is typed as wide as it is drawn");
                entry.Commit();
            }

        // The finished text stands inside its box, at the side where its script starts.
        foreach (var text in new[] { "Some English words for two lines", "این یک متن آزمایشی فارسی است که باید در چند خط نوشته شود." })
            foreach (double? width in new double?[] { null, 150, 280 })
            {
                var mark = new Mark { Tool = Tool.Text, Text = text, Wrap = width, Color = Colors.Black, Font = new TextStyle("Segoe UI", 22), Points = [new(700, 60)] };
                var ink = Ink(Imaging.Render(1500, 500, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1500, 500)); mark.Draw(dc); }));
                var box = Rect.Inflate(mark.Frame, 3, 3);
                Check(box.Contains(ink) && (Lang.IsRightToLeft(text) ? box.Right - ink.Right : ink.X - box.X) < 9, $"\"{text}\" {width}: drawn at {ink}, box {mark.Frame}");
            }

        // The grips while typing.
        Mark? done = null;
        var typed = new TextEntry(paper, new Mark { Tool = Tool.Text, Text = "Some words to break", Font = new TextStyle("Segoe UI", 20), Points = [new(100, 100)] }, 1, m => done = m);
        LayOut(paper, new Size(900, 700));
        double wide = typed.Mark.Frame.Width, high = typed.Mark.Frame.Height;
        System.Windows.Input.Cursor? At(double x, double y) => (VisualTreeHelper.HitTest(paper, new Point(x, y))?.VisualHit as FrameworkElement)?.Cursor;
        Check(At(94, 106) == System.Windows.Input.Cursors.SizeAll && At(97 + 30, 99 + typed.Input.ActualHeight + 3) == System.Windows.Input.Cursors.SizeAll, "the edge between the grips is there to move it");
        Check(At(97, 99) == Box.CursorFor(0) && At(130, 110) != System.Windows.Input.Cursors.SizeAll, "the grips and the text keep their places");
        typed.DragGrip(typed.Mark, 3, new Point(300, 100), new Point(210, 100));
        Check(typed.Mark.Wrap < wide && typed.Mark.Frame.Height > high && typed.Mark.Corner == new Point(100, 100), $"the right grip breaks the lines: {typed.Mark.Frame}");
        typed.DragGrip(typed.Mark, Box.Knob, new Point(150, 50), new Point(200, 60));
        Check(typed.Mark.Angle > 0, "the knob turns it");
        double angle = typed.Mark.Angle;
        var stood = typed.Mark.Points[0];
        typed.DragGrip(typed.Mark, TextEntry.Edge, new Point(98, 98), new Point(128, 88));
        Same(typed.Mark.Points[0], stood + new Vector(30, -10), "its edge moves it");
        typed.Input.Text = "Other words that are longer";
        Same(typed.Mark.Text, "Other words that are longer", "typing goes on");
        typed.Commit();
        Same((done!.Text, done.Angle, done.Wrap != null), ("Other words that are longer", angle, true), "all of it arrives");
        Check(paper.Children.Count == 0, "and nothing stays behind");
        done = null;
        new TextEntry(paper, new Mark { Tool = Tool.Text, Text = "Same", Points = [new(10, 10)] }, 1, m => done = m).Commit();
        Check(done == null, "no change, no undo step");
    }

    /// <summary>A selected area has grips, and takes its pixels along.</summary>
    static void Areas()
    {
        var paper = new CanvasView { Doc = new PaintDocument(Imaging.Render(200, 150, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 200, 150)); dc.DrawRectangle(Brushes.Red, null, new Rect(40, 40, 20, 20)); })), Tool = Tool.Select };
        var doc = paper.Doc;
        void Select() { paper.Press(new Point(30, 30)); paper.MoveTo(new Point(70, 60)); paper.Release(); }
        Select();
        Same(paper.SelectionBox, new Rect(30, 30, 40, 30), "selected");
        paper.Press(new Point(50, 45)); paper.Release();
        Same((paper.SelectionBox, doc.Dirty, doc.Layers.Count), (new Rect(30, 30, 40, 30), false, 1), "a click inside cuts nothing out yet");

        paper.Press(new Point(70, 60)); paper.MoveTo(new Point(110, 90)); paper.Release();
        Same((doc.Layers.Count, doc.Layers[1].Mark!.Bounds), (2, new Rect(30, 30, 80, 60)), "a corner scales the area");
        Same((At(doc.Flatten(), 52, 52), At(doc.Flatten(), 88, 85)), (Red, Red), "with its pixels");
        paper.Press(new Point(80, 70)); paper.MoveTo(new Point(100, 100)); paper.Release();
        Same((doc.Layers.Count, doc.Layers[1].Mark!.Bounds.TopLeft), (2, new Point(50, 60)), "it can be grabbed again with the same tool");
        doc.Undo(); doc.Undo();
        Same((doc.Dirty, At(doc.Flatten(), 42, 42)), (false, Red), "each drag is one undo step");

        paper.Cancel();
        Select();
        paper.Press(new Point(50, 4)); paper.MoveTo(new Point(91, 45)); paper.Release();
        Same((doc.Layers[1].Mark!.Turns, doc.Layers[1].Mark!.Angle, doc.Layers[1].Mark!.Bounds), (1, 0.0, new Rect(35, 25, 30, 40)), "the knob turns it, and a quarter turn is exact");
        doc.Undo();
        paper.Cancel();
        Select();
        paper.Press(new Point(50, 4)); paper.MoveTo(new Point(72, 12)); paper.Release();
        Check(doc.Layers[1].Mark!.Angle is > 20 and < 45, $"or any other angle: {doc.Layers[1].Mark!.Angle}");
        doc.Undo();

        paper.Cancel();
        Select();
        paper.Press(new Point(50, 45)); paper.MoveTo(new Point(100, 100));
        Same(doc.Layers.Count, 2, "cut out while dragging");
        paper.Cancel();
        Same((doc.Layers.Count, doc.Dirty, paper.SelectionBox), (1, false, new Rect(30, 30, 40, 30)), "Esc puts it back and keeps the selection");

        paper.Cancel();
        paper.Tool = Tool.Lasso;
        paper.Press(new Point(35, 35)); foreach (var p in new[] { new Point(65, 35), new Point(65, 65), new Point(35, 65) }) paper.MoveTo(p);
        paper.Release();
        paper.Press(new Point(50, 50)); paper.MoveTo(new Point(120, 50)); paper.Release();
        Same((At(doc.Flatten(), 50, 50), At(doc.Flatten(), 120, 50)), (White, Red), "a freeform area too");
        doc.Undo();

        // Several elements turn around their common middle.
        paper = Board(new Rect(50, 50, 40, 20), new Rect(150, 50, 40, 20));
        paper.PickAll();
        paper.Press(new Point(120, 24)); paper.MoveTo(new Point(200, 60)); paper.Release();
        Same(string.Join(" ", paper.Doc.Marks.Select(m => m.Bounds)), "110,-10,20,40 110,90,20,40", "two at once");
        paper.Doc.Undo();
        Check(!paper.Doc.Dirty, "in one step");
        paper.Tool = Tool.Shape;
        paper.Cancel();
        paper.Press(new Point(60, 60)); paper.Release();
        Same((Picks(paper), paper.Doc.Layers.Count), ("1", 3), "a click with a shape tool picks what is there");
        paper.Cancel();
        paper.Press(new Point(60, 60)); paper.MoveTo(new Point(100, 100)); paper.Release();
        Same(paper.Doc.Layers.Count, 4, "a drag draws over it");
    }

    /// <summary>The paper has grips on all sides and can be turned.</summary>
    static void CanvasEdges()
    {
        var paper = Board(new Rect(50, 50, 40, 20));
        var doc = paper.Doc;
        doc.SetGuides([new Guide(true, 100), new Guide(false, 30)]);
        paper.Color2 = Colors.Blue;
        string State() => $"{doc.Width}x{doc.Height} {doc.Layers[1].Mark!.Bounds} {string.Join(" ", doc.Guides.Select(g => g.At))}";
        string Drag(Point from, Point to) { Move(paper, from, to); string state = State(); doc.Undo(); return state; }
        Same(State(), "400x300 50,50,40,20 100 30", "before");
        Same(Drag(new(-7, 150), new(-27, 150)), "420x300 70,50,40,20 120 30", "the left edge makes room on the left");
        Same(Drag(new(-7, -7), new(23, 13)), "370x280 20,30,40,20 70 10", "the upper left corner cuts both");
        Same(Drag(new(200, -7), new(200, -107)), "400x400 50,150,40,20 100 130", "the upper edge");
        Same(Drag(new(407, -7), new(417, -27)), "410x320 50,70,40,20 100 50", "the upper right corner");
        Same(Drag(new(-7, 307), new(-17, 317)), "410x310 60,50,40,20 110 30", "the lower left corner");
        Same(Drag(new(407, 150), new(457, 150)), "450x300 50,50,40,20 100 30", "the right edge");
        Same(Drag(new(-7, 150), new(900, 150)), "1x300 -349,50,40,20 30", "never gone completely");
        Move(paper, new(-7, 150), new(-27, 150));
        Same((At(doc.Flatten(), 5, 5), At(doc.Flatten(), 25, 5)), (Blue, White), "new paper has the second colour");
        doc.Undo();

        Same(Drag(new(200, -33), new(383, 150)), "300x400 230,50,20,40 100 270", "the knob turns everything by a quarter");
        paper.Press(new(200, -33)); paper.MoveTo(Mark.Spin(new Point(200, -33), 31, new Point(200, 150)), shift: true);
        Same(paper.Angle, 30.0, "in steps with Shift");
        paper.Release();
        Same((doc.Width, doc.Height, doc.Layers[1].Mark!.Angle, At(doc.Flatten(), 3, 3), At(doc.Flatten(), 248, 230)), (497, 460, 30.0, Blue, White), "or by any angle, with paper in the corners");
        var ink = Mark.Middle(doc.Layers[1].Mark!.Frame);
        Same(At(doc.Flatten(), (int)ink.X, (int)ink.Y), unchecked((int)0xFFFF3B30), "elements turn with it");
        doc.Undo();
        Same(State(), "400x300 50,50,40,20 100 30", "one undo step");
        paper.Press(new(200, -33)); paper.MoveTo(new(300, 0)); paper.Cancel(); paper.Release();
        Same(State(), "400x300 50,50,40,20 100 30", "Esc stops it");
    }

    /// <summary>Copied elements come back as what they are.</summary>
    static void Pasting()
    {
        var paper = Board(new Rect(50, 50, 40, 20), new Rect(150, 50, 40, 20));
        var doc = paper.Doc;
        doc.Add(new Mark { Tool = Tool.Text, Text = "Hello", Color = Colors.Red, Font = new TextStyle("Arial", 30), Angle = 25, Wrap = 90, Points = [new(200, 200)] });
        paper.Pick([1, 2]);
        doc.Group();
        doc.Rename(1, "Mine");
        paper.PickAll();
        IReadOnlyList<Layer> Through(PaintDocument picked) => ProjectFile.Unpack(ProjectFile.Pack(picked)).Layers;
        var copied = Through(paper.CopyElements()!);
        paper.Paste(copied, new Point(20, 20));
        Same(string.Join(", ", doc.Layers.Select(l => $"{l.Group}/{l.Name}")), "/Background, Group/Mine, Group/box 2, /Hello, Group (2)/Mine (2), Group (2)/box 2 (2), /Hello (2)", "with names and groups");
        var text = doc.Layers[6].Mark!;
        Same((text.IsText, text.Text, text.Color, text.Font, text.Angle, text.Wrap, text.Points[0]), (true, "Hello", Colors.Red, new TextStyle("Arial", 30), 25.0, (double?)90, new Point(216, 216)), "a text stays a text, a little beside the first one");
        Same(Picks(paper), "4 5 6", "all of it is picked");
        doc.Undo();
        Same(doc.Layers.Count, 4, "in one undo step");
        paper.Pick(2);
        Same(Through(paper.CopyElements()!)[0].Group, null, "one layer of a group comes alone");
        paper.Pick(3);
        copied = Through(paper.CopyElements()!);
        paper.DeleteLayers();
        paper.Paste(copied, new Point(20, 20));
        Same(doc.Active.Mark!.Points[0], new Point(200, 200), "cut and pasted it is back in its place");
        var small = new CanvasView { Doc = PaintDocument.Blank(100, 80), Tool = Tool.Move };
        small.Paste(copied, new Point(20, 20));
        Check(small.Doc.Area.IntersectsWith(small.Doc.Active.Mark!.Bounds) && small.Doc.Width == 100, "on smaller paper it is put where it can be seen");
        paper.SelectAll();
        Check(paper.CopyElements() == null, "a selected area is a picture");

        // New snips for the open picture.
        var before = doc.Layers.Count;
        paper.AddSnip([new Layer("Snip", null, Mark.Picture(Noise(500, 100), default)), new Layer("Arrow", null, new Mark { Tool = Tool.Shape, Shape = ShapeKind.Arrow, Points = [new(10, 10), new(60, 60)] })], new Point(30, 40));
        Same((doc.Width, doc.Height, doc.Layers.Count - before), (500, 300, 2), "a wide snip makes the paper wider");
        Same((doc.Layers[^2].Mark!.Bounds.TopLeft, doc.Layers[^1].Mark!.Points[0]), (new Point(0, 40), new Point(10, 50)), "its drawings stay in place on it");
        doc.Undo();
        Same((doc.Width, doc.Layers.Count), (400, before), "one undo step");
    }

    /// <summary>Drawing, picking and correcting on the frozen screen.</summary>
    static void Instant()
    {
        var overlay = new OverlayWindow(Noise(600, 400), new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle, adding: true);
        void Drag(Point a, Point b, bool shift = false) { overlay.Press(a); overlay.MoveTo(b, shift); overlay.Release(); }
        ToggleButton Pointer() => ((StackPanel)overlay.FindName("Tools")).Children.OfType<ToggleButton>().First();
        Drag(new(50, 40), new(449, 339));
        Check(Pointer().IsChecked == true, "it starts with the pointer");
        // A click switches the button itself before it is reported.
        void Click(ToggleButton button) { button.IsChecked = button.IsChecked != true; Press(button); }
        ToggleButton Arrow() => ((StackPanel)overlay.FindName("Tools")).Children.OfType<ToggleButton>().First(b => b.Tag is ShapeKind.Arrow);
        Click(Arrow());
        Check((Pointer().IsChecked, Arrow().IsChecked) == (false, true), "until a tool is taken");
        Click(Pointer());
        Check((Pointer().IsChecked, Arrow().IsChecked) == (true, false), "and the pointer button puts it away");
        Click(Pointer());
        Check(Pointer().IsChecked == true, "a second click on the pointer changes nothing");
        Click(Arrow());
        Drag(new(100, 100), new(200, 150));
        Drag(new(200, 150), new(260, 180));
        Same((overlay.Marks.Count, overlay.Marks[0].Points[1]), (1, new Point(260, 180)), "a new arrow has its grips at once");
        Drag(new(150, 125), new(160, 155));
        Same((overlay.Marks.Count, overlay.Marks[0].Points[0]), (1, new Point(110, 130)), "and can be moved with the same tool");
        Drag(new(300, 100), new(400, 100));
        Same(overlay.Marks.Count, 2, "elsewhere a second one is drawn");
        overlay.Press(new(110, 130)); overlay.Release();
        Drag(new(110, 130), new(90, 90));
        Same((overlay.Marks.Count, overlay.Marks[0].Points[0]), (2, new Point(90, 90)), "a click picks the first one again");
        overlay.SetTool(ShapeKind.Rectangle);
        Drag(new(300, 200), new(400, 240));
        Drag(new(350, 174), new(396, 220));
        Same((overlay.Marks[2].Turns, overlay.Marks[2].Angle, overlay.Marks[2].Frame), (1, 0.0, new Rect(330, 170, 40, 100)), "the knob turns a rectangle");
        Drag(new(449, 190), new(499, 190));
        overlay.SetTool(Tool.Text);
        overlay.Press(new(120, 250)); overlay.MoveTo(new(220, 260)); overlay.Release();
        var input = Tree((DependencyObject)overlay.FindName("Surface")).OfType<TextBox>().Single();
        input.Text = "Words that need two lines";
        overlay.Press(new(130, 60)); overlay.Release();
        Same((overlay.Marks.Count, overlay.Marks[3].Wrap), (4, (double?)100), "a dragged text box has that width");
        overlay.SetTool(null);
        Check(Pointer().IsChecked == true, "back to the pointer");

        IReadOnlyList<Layer>? parts = null;
        overlay.AddRequested += p => parts = p;
        var add = (Button)overlay.FindName("AddNowButton");
        Check(add.Visibility == Visibility.Visible && ((UIElement)overlay.FindName("AddButton")).Visibility == Visibility.Collapsed, "the main button adds");
        Press(add);
        Same(string.Join(", ", parts!.Select(p => p.Name)), "Snip, Arrow, Arrow, Rectangle, Words that need …", "the snip and its drawings as layers");
        Same(parts![0].Mark!.Bounds, new Rect(0, 0, 450, 300), "with the area that was made wider while something was picked");

        var several = new OverlayWindow(Noise(600, 400), new Int32Rect(0, 0, 600, 400), [], SnipMode.Several, adding: true);
        ((RadioButton)((StackPanel)several.FindName("Modes")).Children[4]).IsChecked = true;
        foreach (var x in new[] { 20, 200 }) { several.Press(new(x, 50)); several.MoveTo(new(x + 99, 149)); several.Release(); }
        parts = null;
        several.AddRequested += p => parts = p;
        Press((Button)several.FindName("DoneButton"));
        Same(string.Join(" ", parts!.Select(p => p.Mark!.Bounds)), "0,0,100,100 180,0,100,100", "several areas come without the paper around them");
    }

    /// <summary>Whatever can be drawn can be picked, moved, changed and deleted afterwards, on the overlay and in the editor.</summary>
    static void Handling()
    {
        var by = new Vector(36, 24);
        static Point Shifted(Mark mark, Vector by) => mark.Frame.TopLeft + by;
        // On its line where it has no inside, and away from the grips.
        static Point Grab(Mark mark) => mark is { Tool: Tool.Shape, Shape: ShapeKind.Rectangle } ? mark.Frame.TopLeft + new Vector(0, mark.Frame.Height / 4) : Mark.Middle(mark.Frame);

        OverlayWindow overlay = null!;
        void Drag(Point a, Point b) { overlay.Press(a); overlay.MoveTo(b); overlay.Release(); }
        void Click(Point p, int clicks = 1) { overlay.Press(p, clicks); overlay.Release(); }
        TextBox? Box() => Tree((DependencyObject)overlay.FindName("Surface")).OfType<TextBox>().SingleOrDefault();
        void Write(Point at, string text) { overlay.SetTool(Tool.Text); Click(at); Box()!.Text = text; Click(new(40, 380)); }
        void Open() { overlay = new OverlayWindow(Noise(600, 400), new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle); overlay.Select(new Rect(20, 20, 560, 370)); }
        foreach (object tool in new object[] { Tool.Brush, ShapeKind.Line, ShapeKind.Arrow, ShapeKind.Rectangle, Tool.Highlighter, Tool.Text, Tool.Number, Tool.Redact })
        {
            Open();
            if (tool is Tool.Text) Write(new(200, 120), "Some words");
            else { overlay.SetTool(tool); if (tool is Tool.Number) Click(new(200, 120)); else Drag(new(200, 120), new(360, 320)); }
            overlay.SetTool(null);
            var old = overlay.Marks.Single();
            Drag(Grab(old), Grab(old) + by);
            Same((overlay.Marks.Count, overlay.Marks[0].Frame.TopLeft), (1, Shifted(old, by)), $"overlay, {tool}: the pointer moves it");
            Press((Button)((Panel)overlay.FindName("Swatches")).Children[5]);
            Same(overlay.Marks[0].Color, OverlayWindow.QuickColors[5], $"overlay, {tool}: and it stays picked for another color");
            Same(((UIElement)overlay.FindName("RedactOptions")).Visibility == Visibility.Visible, tool is Tool.Redact, $"overlay, {tool}: how it hides can be changed only for a redacted area");
            if (tool is Tool.Text or Tool.Number)
            {
                Click(Grab(overlay.Marks[0]), clicks: 2);
                Box()!.Text = "7";
                Click(new(40, 380));
                Same(overlay.Marks[0].Text, "7", $"overlay, {tool}: a double-click retypes it");
            }
            Click(Grab(overlay.Marks[0]));
            overlay.DeletePicked();
            Same(overlay.Marks.Count, 0, $"overlay, {tool}: deleted");
        }

        // Text and dots with their own tools.
        Open();
        Write(new(200, 120), "Some words");
        var text = overlay.Marks.Single();
        Drag(Grab(text), Grab(text) + by);
        Same((overlay.Marks.Count, overlay.Marks[0].Points[0], Box()), (1, text.Points[0] + by, null), "overlay: the text tool drags a text");
        Click(Grab(overlay.Marks[0]));
        Same(Box()?.Text, "Some words", "overlay: and a click types in it");
        Click(new(40, 380));
        overlay.SetTool(Tool.Number);
        Click(new(400, 300));
        Drag(new(400, 300), new(420, 310));
        Same((overlay.Marks.Count, Mark.Middle(overlay.Marks[1].Frame)), (2, new Point(420, 310)), "overlay: the tool for dots drags a dot");

        // Emptying a text deletes that text and nothing else.
        overlay.SetTool(Tool.Text);
        Click(Grab(overlay.Marks[0]));
        Box()!.Text = "";
        Click(new(40, 380));
        overlay.DeletePicked();
        Same(string.Join(" ", overlay.Marks.Select(m => m.Text)), "1", "overlay: an emptied text is gone, and the next element is not picked instead");
        overlay.SetTool(Tool.Text);
        Drag(new(100, 200), new(220, 200));
        Click(new(40, 380));
        Same(overlay.Marks.Count, 1, "overlay: a text box without text leaves nothing");

        // Partly outside the picked area it can still be brought back.
        Open();
        overlay.Select(new Rect(20, 20, 300, 300));
        Write(new(200, 120), "Some long words");
        overlay.SetTool(null);
        text = overlay.Marks.Single();
        Drag(Grab(text), Grab(text) + new Vector(100, 0));
        var outside = Mark.Middle(overlay.Marks[0].Frame) + new Vector(25, 0);
        Check(outside.X > 321, "beside the area");
        Drag(outside, outside - new Vector(100, 0));
        Same(overlay.Marks[0].Points[0], text.Points[0], "overlay: a picked text is grabbed beside the area too");

        // A key takes the element away while the mouse holds it, before and after it has moved.
        foreach (bool pulled in new[] { false, true })
            foreach (object? tool in new object?[] { null, Tool.Text })
                foreach (string key in new[] { "delete", "tool" })
                {
                    Open();
                    Write(new(200, 120), "Some words");
                    overlay.SetTool(tool);
                    overlay.Press(Grab(text));
                    if (pulled) overlay.MoveTo(Grab(text) + by);
                    if (key == "delete") overlay.DeletePicked(); else overlay.SetTool(tool);
                    overlay.MoveTo(Grab(text) + by * 2);
                    overlay.Release();
                    Same((overlay.Marks.Count, overlay.Marks.FirstOrDefault()?.Points[0], Box()), (key == "delete" ? 0 : 1, key == "delete" ? null : (Point?)new Point(200, 120), null), $"overlay, {tool ?? "pointer"}, {key} during a drag, moved {pulled}");
                }

        // Between the grips there is always something to hold a small one by.
        foreach (double px in new[] { 1.0, 2 })
            foreach (var small in new[] { new Mark { Tool = Tool.Text, Text = "A", Font = new TextStyle("Segoe UI", 15), Points = [new(50, 50)] }, Mark.Dot("1", new(50, 50), 24, Colors.Red, 1, 0), Mark.Picture(Noise(12, 12), new(50, 50)) })
            {
                Same(small.HandleAt(Mark.Middle(small.Frame), px), -1, $"{small.Describe()} at {px}: its middle is no grip");
                Same(small.HandleAt(small.Frame.BottomRight, px), 4, $"{small.Describe()} at {px}: its corner is one");
            }

        // The editor, where a picked element also goes along with its own tool.
        CanvasView paper = null!;
        IEnumerable<TextBox> Boxes() => paper.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>());
        List<Point> ends = [new(200, 120), new(360, 320)];
        foreach (var element in new[] { Tool.Pencil, Tool.Brush, Tool.Calligraphy, Tool.Highlighter }.Select(t => new Mark { Tool = t, Size = 8, Points = ends })
            .Concat(new[] { ShapeKind.Line, ShapeKind.Arrow, ShapeKind.Rectangle }.Select(s => new Mark { Tool = Tool.Shape, Shape = s, Size = 8, Points = ends }))
            .Concat([Mark.Dot("1", new(200, 120), 40, Colors.Red, 1, 0), new Mark { Tool = Tool.Text, Text = "Some words", Points = [new(200, 120)] }, Mark.Redaction(Cover.Solid, ends[0]).With(m => m.Points = ends), Mark.Picture(Noise(90, 60), ends[0]), Mark.Picture(Noise(90, 60), ends[0], Tool.Airbrush)]))
            foreach (var tool in element.Image == null ? new[] { Tool.Move, element.Tool } : [Tool.Move])
            {
                string what = $"editor, {element.Describe()} with {tool}";
                paper = new CanvasView { Doc = PaintDocument.Blank(600, 400), Tool = Tool.Move };
                paper.Doc.Add(element);
                CanvasPick(Grab(element));
                Check(paper.Element != null, $"{what}: picked");
                paper.Tool = tool;
                paper.Press(Grab(element)); paper.MoveTo(Grab(element) + by); paper.Release();
                Same((paper.Doc.Layers.Count, paper.Doc.Layers[1].Mark!.Frame.TopLeft, Boxes().Count()), (2, Shifted(element, by), 0), $"{what}: moved");
                paper.Delete();
                Same(paper.Doc.Layers.Count, 1, $"{what}: deleted");
            }
        void CanvasPick(Point p) { paper.Press(p); paper.Release(); }

        foreach (bool pulled in new[] { false, true })
            foreach (var tool in new[] { Tool.Move, Tool.Text })
                foreach (string key in new[] { "delete", "escape" })
                {
                    paper = new CanvasView { Doc = PaintDocument.Blank(600, 400), Tool = tool };
                    paper.Doc.Add(text);
                    paper.Press(Grab(text));
                    if (pulled) paper.MoveTo(Grab(text) + by);
                    if (key == "delete") paper.Delete(); else paper.Cancel();
                    paper.MoveTo(Grab(text) + by * 2);
                    paper.Release();
                    Same((paper.Doc.Layers.Count, paper.Doc.Marks.FirstOrDefault()?.Points[0], Boxes().Count()), (key == "delete" ? 1 : 2, key == "delete" ? null : (Point?)text.Points[0], 0), $"editor, {tool}, {key} during a drag, moved {pulled}");
                }

        paper = new CanvasView { Doc = PaintDocument.Blank(600, 400), Tool = Tool.Text };
        paper.Doc.Add(text);
        paper.Doc.Add(Mark.Dot("1", new(400, 300), 40, Colors.Red, 1, 0));
        CanvasPick(Grab(text));
        Same(Boxes().SingleOrDefault()?.Text, text.Text, "editor: a click with the text tool types in it");
        Boxes().Single().Text = "";
        paper.Commit();
        paper.Delete();
        Same(string.Join(", ", paper.Doc.Layers.Select(l => l.Name)), "Background, Dot 1", "editor: an emptied text is gone, and the next element is not picked instead");
        paper.Press(new(100, 200)); paper.MoveTo(new(220, 200)); paper.Release();
        paper.Commit();
        Same(paper.Doc.Layers.Count, 2, "editor: a text box without text leaves nothing");
    }

    static void Leave(TextBox box) => box.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent });
    static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    static void Press(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));

    /// <summary>The layer list, the number boxes and the style controls of the editor.</summary>
    static void Panel()
    {
        var editor = new EditorWindow();
        var content = (FrameworkElement)editor.Content;
        var paper = (CanvasView)editor.FindName("Paper");
        var doc = paper.Doc;
        var list = (ListBox)editor.FindName("LayerList");
        for (int i = 1; i <= 5; i++) doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Color = Colors.Red, Size = i, Points = [new Point(i * 100, 50), new Point(i * 100 + 60, 90)] }, $"box {i}");
        ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().First(b => (Tool)b.Tag == Tool.Move).IsChecked = true;
        LayOut(content, new Size(1200, 900));

        IEnumerable<EditorWindow.LayerRow> All() => list.Items.Cast<EditorWindow.LayerRow>();
        EditorWindow.LayerRow Row(string name) => All().First(r => r.Name == name);
        string Rows() => string.Join(" ", All().Select(r => (r.IsGroup ? $"[{r.Name}]" : r.Group != null ? $"-{r.Name}" : r.Name).Replace("box ", "").Replace("Background", "B") + (list.SelectedItems.Contains(r) ? "*" : "")));
        T Part<T>(string row, string tip = "") where T : FrameworkElement
        {
            list.UpdateLayout();
            return Tree(list.ItemContainerGenerator.ContainerFromItem(Row(row))).OfType<T>().Single(e => tip == "" || tip.Equals(e.ToolTip));
        }

        Same(Rows(), "5* 4 3 2 1 B", "rows after drawing");
        list.SelectedItem = Row("box 2");
        Same((Rows(), Picks(paper)), ("5 4 3 2* 1 B", "2"), "a click in the list");
        list.SelectedItems.Add(Row("box 3"));
        Same((Rows(), Picks(paper), doc.ActiveIndex), ("5 4 3* 2* 1 B", "2 3", 3), "a second one with Ctrl");
        editor.Arrange("Group");
        Same((Rows(), Picks(paper)), ("5 4 [Group]* -3* -2* 1 B", "2 3"), "a group has a heading");
        list.SelectedItem = Row("box 3");
        Same((Rows(), Picks(paper)), ("5 4 [Group] -3* -2 1 B", "3"), "one of the group");
        list.SelectedItem = Row("Group");
        Same((Rows(), Picks(paper)), ("5 4 [Group]* -3* -2* 1 B", "2 3"), "the heading stands for the group");
        list.SelectedItems.Add(Row("box 5"));
        Same(Picks(paper), "2 3 5", "one more beside the group");
        list.SelectedItems.Remove(Row("Group"));
        Same((Rows(), Picks(paper)), ("5* 4 [Group] -3 -2 1 B", "5"), "Ctrl on the heading drops the group");
        list.SelectedItems.Clear();
        Same(Rows(), "5* 4 [Group] -3 -2 1 B", "one layer always stays picked");

        Press(Part<ToggleButton>("Group", "Open or close the group"));
        Same(Rows(), "5* 4 [Group] 1 B", "a closed group");
        list.SelectedItem = Row("Group");
        Same((Rows(), Picks(paper)), ("5 4 [Group]* 1 B", "2 3"), "picking a closed group");
        paper.Pick(2);
        Same(Rows(), "5 4 [Group] -3 -2* 1 B", "it opens when only one of it is picked");
        list.SelectedItem = Row("Group");
        Press(Part<ToggleButton>("Group", "Show or hide layer"));
        Check(!doc.Layers[2].Visible && !doc.Layers[3].Visible && doc.Layers[1].Visible, "the eye of a group hides all of it");
        Press(Part<ToggleButton>("Group", "Show or hide layer"));
        Check(doc.Layers[2].Visible && doc.Layers[3].Visible, "and shows it again");

        // Renaming
        void Rename(string row, string name)
        {
            list.SelectedItem = Row(row);
            editor.Arrange("Rename");
            var box = Part<TextBox>(row);
            Same((box.Visibility, box.Text), (Visibility.Visible, row), "the name opens for typing");
            box.Text = name;
            Leave(box);
            Same(box.Visibility, Visibility.Collapsed, "and closes");
        }
        Rename("box 1", " Header ");
        Same(doc.Layers[1].Name, "Header", "renamed layer");
        Rename("Header", "  ");
        Same(doc.Layers[1].Name, "Header", "an empty name is not taken");
        doc.Undo();
        Same(doc.Layers[1].Name, "box 1", "renaming is undone in one step");
        Rename("Group", "Buttons");
        Same(Rows(), "5 4 [Buttons]* -3* -2* 1 B", "renamed group");
        Lang.Use("de");
        Same(Rows(), "5 4 [Buttons]* -3* -2* 1 Hintergrund", "own names stay in every language");
        Lang.Use("en");

        // Dragging rows
        string Drop(string what, string on, double part)
        {
            list.SelectedItem = Row(what);
            var (place, group, _) = editor.LandingAt(Row(on), part);
            doc.MoveTo(place, group);
            string rows = Rows().Replace("*", "");
            if (rows != "5 4 [Buttons] -3 -2 1 B") doc.Undo();
            Same(Rows().Replace("*", ""), "5 4 [Buttons] -3 -2 1 B", $"undone: {what} on {on}");
            return rows;
        }
        Same(Drop("box 1", "box 4", 0.2), "5 1 4 [Buttons] -3 -2 B", "above a row");
        Same(Drop("box 1", "box 5", 0.8), "5 1 4 [Buttons] -3 -2 B", "below a row");
        Same(Drop("box 5", "Buttons", 0.5), "4 [Buttons] -5 -3 -2 1 B", "into a group by its heading");
        Same(Drop("box 5", "box 3", 0.9), "4 [Buttons] -3 -5 -2 1 B", "into a group between its rows");
        Same(Drop("box 2", "box 5", 0.1), "2 5 4 [Buttons] -3 1 B", "out of a group");
        Same(Drop("box 2", "Buttons", 0.1), "5 4 2 [Buttons] -3 1 B", "out of a group onto its upper edge");
        Same(Drop("Buttons", "box 5", 0.1), "[Buttons] -3 -2 5 4 1 B", "a whole group");
        Same(Drop("box 5", "Background", 0.9), "4 [Buttons] -3 -2 1 5 B", "never below the background");
        Same(Drop("Buttons", "box 3", 0.2), "5 4 [Buttons] -3 -2 1 B", "a group onto itself changes nothing");

        list.SelectedItem = Row("Background");
        Check(!editor.CanDrag, "the background can't be dragged");
        list.SelectedItem = Row("box 5");
        Check(editor.CanDrag, "all others can");

        // Text that is still being typed becomes a layer, and that must not turn a click on another row into one on the text.
        foreach (var (name, index) in new[] { ("box 4", 5), ("Buttons", 2) })
        {
            paper.Pick(1);
            var clicked = Row(name);
            var typed = Tree(paper).OfType<TextBox>().ToHashSet();
            paper.Tool = Tool.Text;
            paper.Press(new Point(700, 400));
            paper.Release();
            Tree(paper).OfType<TextBox>().Single(b => !typed.Contains(b)).Text = "new";
            Check(editor.FinishBefore(clicked), "the rows have moved");
            Same(doc.Layers[doc.Selection[0]].Name, name == "Buttons" ? "box 2" : name, "what was clicked is picked");
            editor.Arrange("Delete");
            string left = string.Join(" ", doc.Layers.Select(l => l.Name));
            Check(left.Contains("new") && !left.Contains(name == "Buttons" ? "box 2" : name), $"the clicked one is deleted, not the text: {left}");
            doc.Undo();
            doc.Undo();
            paper.Tool = Tool.Move;
            Same(Rows().Replace("*", ""), "5 4 [Buttons] -3 -2 1 B", "undone");
        }

        // Numbers for place and size
        TextBox Field(string name) => (TextBox)editor.FindName("Box" + name);
        void Type(string field, string text) { Field(field).Text = text; Leave(Field(field)); }
        string Fields() => string.Join(" ", new[] { "X", "Y", "W", "H" }.Select(f => Field(f).Text));
        list.SelectedItem = Row("box 5");
        list.SelectedItem = Row("box 1");
        Same(Fields(), "100 50 60 40", "the boxes show place and size");
        Type("X", "\u06F1\u06F2\u06F0");
        Same(paper.Element!.Bounds.X, 120, "Persian digits are numbers too");
        Type("W", "80");
        Same(paper.Element!.Bounds, new Rect(120, 50, 80, 40), "a new width");
        Type("H", "abc");
        Same(Fields(), "120 50 80 40", "anything else is put back");
        list.SelectedItem = Row("Buttons");
        Same(Fields(), "200 50 160 40", "a group as a whole");
        Type("Y", "70");
        Same((doc.Layers[2].Mark!.Bounds.Y, doc.Layers[3].Mark!.Bounds.Y), (70, 70), "moves together");
        paper.Cancel();
        Same(Fields(), "   ", "empty when nothing is picked");
        Check(!((UIElement)editor.FindName("AlignButtons")).IsEnabled, "and nothing to line up");

        // One change of style leaves all other differences.
        doc.Change(1, doc.Layers[1].Mark!.With(m => (m.Color, m.Fill) = (Colors.Blue, Colors.Yellow)));
        doc.Add(new Mark { Tool = Tool.Text, Text = "Hi", Color = Colors.Green, Font = new TextStyle("Arial", 30, Bold: true), Points = [new Point(20, 300)] });
        paper.PickAll();
        string Looks() => string.Join(" ", doc.Marks.Select(m => m.IsText ? $"{m.Color} {m.Font.Family} {m.Font.Size} {m.Font.Bold}" : $"{m.Color}/{m.Size}/{m.Fill}"));
        string before = Looks();
        var slider = (Slider)editor.FindName("SizeSlider");
        slider.Value = 20;
        slider.Value = 12;
        Same(Looks(), System.Text.RegularExpressions.Regex.Replace(before, @"/\d+/", "/12/"), "thickness");
        doc.Undo();
        Same(Looks(), before, "a drag of the slider is one undo step");
        paper.Pick(1);
        Press(Tree(content).OfType<Button>().First(b => b.ToolTip is "Swap colors (X)"));
        Same((doc.Layers[1].Mark!.Color, doc.Layers[1].Mark!.Fill), (Colors.Yellow, (Color?)Colors.Blue), "swapped colors");
        doc.Undo();
        Same(Looks(), before, "in one undo step");
        paper.PickAll();
        ((ToggleButton)editor.FindName("ItalicBox")).IsChecked = true;
        Press((ToggleButton)editor.FindName("ItalicBox"));
        Same(Looks(), before, "only italics changed");
        Check(doc.Marks.Last().Font.Italic, "italic");
        var (outline, fill) = ((CheckBox)editor.FindName("OutlineBox"), (CheckBox)editor.FindName("FillBox"));
        (outline.IsChecked, fill.IsChecked) = (false, false);
        Press(outline);
        Check(fill.IsChecked == true && doc.Marks.Where(m => !m.IsText).All(m => m is { Outline: false, Fill: not null }), "without an outline everything is filled");
        Same(doc.Layers[1].Mark!.Fill, Colors.Yellow, "its own fill stays");

        editor.Arrange("Lock");
        Same(Picks(paper), "", "locked layers can't be changed");
        Check(All().Where(r => r.Index != 0).All(r => r.Locked), "the rows show the lock");
        Press(Part<ToggleButton>("Buttons", "Unlock"));
        Check(!doc.Layers[2].Locked && !doc.Layers[3].Locked && doc.Layers[1].Locked, "the lock in the row of a group frees that group");

        foreach (var (scale, step) in new[] { (1.0, 100.0), (8, 10), (32, 2), (0.1, 1000), (0.5, 200) }) Same(Ruler.Step(scale), step, $"ruler at {scale}");
    }

    /// <summary>The start screen shows only what starts a snip, until Edit Mode brings up the rest.</summary>
    static void StartScreen()
    {
        var start = new StartWindow();
        var view = (FrameworkElement)start.Content;
        LayOut(view, new Size(54, 420));
        Same((view.DesiredSize.Width, view.DesiredSize.Height <= 516), (54.0, true), $"it fits on a small display at 200%: {view.DesiredSize}");
        Check(start.ModeIcon.Text != "", "it shows what will be snipped");
        MenuItem Item(Button button, string tag) => button.ContextMenu.Items.OfType<MenuItem>().First(i => (string)i.Tag == tag);
        Press(Item(start.ModeButton, "Window"));
        Press(Item(start.DelayButton, "5"));
        Same((start.DelayText.Text, start.NoDelay.Visibility), ("5 s", Visibility.Collapsed), "and after how long");
        var editor = new EditorWindow();
        Same((editor.ModeIcon.Text, editor.DelayText.Text), (start.ModeIcon.Text, "5 s"), "an editor begins with the same choice");
        Press(Item(editor.ModeButton, "Rectangle"));
        Press(Item(editor.DelayButton, "0"));
        Same((new StartWindow().ModeIcon.Text, new StartWindow().NoDelay.Visibility), (editor.ModeIcon.Text, Visibility.Visible), "and the other way round");
        Press(start.Head);
        Same((start.Folded, start.Controls.Visibility), (true, Visibility.Hidden), "it folds into the circle");
        start.Fold(false);
        // The pin of each bar is its own.
        start.PinButton.IsChecked = true;
        Press(start.PinButton);
        Same((new StartWindow().Pinned, new RecordingWindow(new Int32Rect(0, 0, 200, 200)).Pinned), (true, false), "the pin is remembered");
        start.PinButton.IsChecked = false;
        Press(start.PinButton);
        Same((editor.Title, editor.ResizeMode), ("Untitled - SnipPro", ResizeMode.CanResize), "an editor is only an editor");

        // The editor folds in the same way.
        string Parts() => string.Join(" ", new[] { "Head", "CommandsPart", "SettingsPart", "ToolsPart", "SidePart", "StatusPart", "FilmPart", "PaperPart" }.Where(name => ((UIElement)editor.FindName(name)).Visibility == Visibility.Visible));
        Press(editor.Head);
        Same(Parts(), "Head PaperPart", "only the paper and the circle are left");
        Press(editor.Head);
        Same(Parts(), "Head CommandsPart SettingsPart ToolsPart SidePart StatusPart PaperPart", "and the rest comes back, without a timeline for a picture");
        // At the smallest size every tool still shows, in a second column if need be.
        LayOut((FrameworkElement)editor.Content, new Size(editor.MinWidth - 16, editor.MinHeight - 39));
        var part = (FrameworkElement)editor.FindName("ToolsPart");
        foreach (var tool in ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().Where(b => b.Visibility == Visibility.Visible))
            Check(new Rect(part.RenderSize).Contains(new Rect(tool.TranslatePoint(default, part), tool.RenderSize)), $"{tool.Tag} is in view");
    }

    /// <summary>The New button with its choices, and the overlay for videos.</summary>
    static void SnipBar()
    {
        var editor = new EditorWindow();
        MenuItem Item(string button, string tag) => ((Button)editor.FindName(button)).ContextMenu.Items.OfType<MenuItem>().First(i => (string)i.Tag == tag);
        string Shown() => string.Join(" ", ((Button)editor.FindName("ModeButton")).ContextMenu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Where(i => i.Tag != null).Select(i => i.Tag + (i.IsChecked ? "*" : "")));
        string icon = ((TextBlock)editor.FindName("ModeIcon")).Text;
        Same(Shown(), "Rectangle* Window Screen Freeform Several Last", "what can be snipped");
        Press(Item("ModeButton", "Freeform"));
        Same(Shown(), "Rectangle Window Screen Freeform* Several Last", "freeform");
        Check(((TextBlock)editor.FindName("ModeIcon")).Text != icon, "the button shows the choice");
        Check(OverlayWindow.CanRecord(SnipMode.Window) && !OverlayWindow.CanRecord(SnipMode.Freeform), "videos are always rectangles");
        Press(Item("DelayButton", "5"));
        Same((((TextBlock)editor.FindName("DelayText")).Text, ((UIElement)editor.FindName("NoDelay")).Visibility), ("5 s", Visibility.Collapsed), "the button shows the delay");
        Same(((TextBlock)new EditorWindow().FindName("DelayText")).Text, "5 s", "another window starts with the same choices");
        Press(Item("ModeButton", "Rectangle"));
        Press(Item("DelayButton", "0"));
        Same((Shown(), ((TextBlock)editor.FindName("DelayText")).Visibility), ("Rectangle* Window Screen Freeform Several Last", Visibility.Collapsed), "back to pictures at once");

        var overlay = new OverlayWindow(Noise(600, 400), new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle, canAdd: true, record: true);
        LayOut((FrameworkElement)overlay.Content, new Size(600, 400));
        Visibility Bar(string name) => ((UIElement)overlay.FindName(name)).Visibility;
        overlay.Press(new Point(100, 100));
        overlay.MoveTo(new Point(110, 110));
        overlay.Release();
        Same((Bar("RecordBar"), Bar("ToolBar"), Bar("ActionBar")), (Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), "only recording is offered");
        var start = (Button)overlay.FindName("StartButton");
        Check(!start.IsEnabled, "too small for a video");
        overlay.Select(new Rect(50, 60, 300, 200));
        Check(start.IsEnabled, "large enough");
        Int32Rect? area = null;
        Same(overlay.RecordLimit, null, "recording defaults to manual stop");
        ((ComboBox)overlay.FindName("StopAfter")).SelectedIndex = 3;
        Same(overlay.RecordLimit, (TimeSpan?)TimeSpan.FromMinutes(1), "the recording limit uses active time");
        bool closedBeforeRecording = false;
        overlay.Closed += (_, _) => closedBeforeRecording = true;
        overlay.RecordRequested += (a, limit) =>
        {
            Check(closedBeforeRecording && limit == TimeSpan.FromMinutes(1), "recording carries the limit after the overlay was released");
            area = a;
        };
        Press(start);
        Same(area, new Int32Rect(50, 60, 300, 200), "the picked area is recorded");
    }

    static void LastArea()
    {
        // Two monitors, the right one lower. The bottom left and top right corners of the desktop belong to none.
        Rect full = new(0, 0, 3840, 1400), left = new(0, 0, 1920, 1080), right = new(1920, 320, 1920, 1080);
        Rect Again(double x, double y, double w, double h, params Rect[] monitors) => OverlayWindow.Again(new Rect(x, y, w, h), monitors.Aggregate(Rect.Union), monitors);
        Same(Again(100, 200, 300, 150, left, right), new Rect(100, 200, 300, 150), "the same place");
        Same(Again(1800, 500, 300, 150, left, right), new Rect(1800, 500, 300, 150), "also across two monitors");
        Same(Again(0, 0, 3840, 1400, left, right), full, "and all of them");
        Same(Again(2500, 700, 300, 150, left), new Rect(1620, 700, 300, 150), "without its monitor it moves to the one that is left, with its size");
        Same(Again(-900, 100, 300, 150, left), new Rect(0, 100, 300, 150), "from the left side too");
        Same(Again(2500, 700, 2500, 1300, left), left, "and shrinks only when there is no room");
        Same(Again(100, 1200, 300, 150, left, right), new Rect(100, 930, 300, 150), "out of a corner that no monitor shows");
        Check(OverlayWindow.Again(new Rect(9000, 9000, 50, 50), new Rect(0, 0, 600, 400), []) == new Rect(550, 350, 50, 50), "or into the desktop when no monitor is known");

        // On the overlay, on a desktop that begins left of the first monitor.
        var desktop = new Int32Rect(-200, -100, 600, 400);
        OverlayWindow Open(Int32Rect? last, bool record = false) => new(Noise(600, 400), desktop, [], SnipMode.Rectangle, canAdd: true, record: record, last: last);
        RadioButton Button(OverlayWindow window) => ((StackPanel)window.FindName("Modes")).Children.OfType<RadioButton>().Single(b => (SnipMode)b.Tag == SnipMode.Last);
        Same((Button(Open(null)).Visibility, Button(Open(new Int32Rect(1, 2, 30, 40))).Visibility, Button(Open(new Int32Rect(1, 2, 30, 40), record: true)).Visibility), (Visibility.Collapsed, Visibility.Visible, Visibility.Visible), "the button is there once there is an area, also for videos");
        var first = Open(null);
        first.Press(new Point(250, 150)); first.MoveTo(new Point(349, 209)); first.Release();
        Check(first.Taken == null, "a picked area alone is not remembered");
        IReadOnlyList<Layer>? parts = null;
        first.AddRequested += p => parts = p;
        Press((Button)first.FindName("AddButton"));
        Same(first.Taken, new Int32Rect(50, 50, 100, 60), "a taken one is, where it was on the screen");
        var second = Open(first.Taken);
        Button(second).IsChecked = true;
        var picture = second.Compose();
        Same((picture.Width, picture.Height), (100, 60), "one click picks it again");
        Check(Imaging.Pixels(picture.Flatten()).SequenceEqual(Imaging.Pixels(Imaging.Crop(Noise(600, 400), new Int32Rect(250, 150, 100, 60)))), "the very same pixels");
        Check(((RadioButton)((StackPanel)second.FindName("Modes")).Children[0]).IsChecked == true && Button(second).IsChecked == false, "and goes on as a rectangle, so it can be picked again");
        second.Press(new Point(300, 180)); second.MoveTo(new Point(310, 185)); second.Release();
        Press((Button)second.FindName("AddButton"));
        Same(second.Taken, new Int32Rect(60, 55, 100, 60), "moved, the new place counts");

        var free = new OverlayWindow(Noise(600, 400), desktop, [], SnipMode.Rectangle, canAdd: true);
        ((RadioButton)((StackPanel)free.FindName("Modes")).Children[3]).IsChecked = true;
        free.Press(new Point(50, 50)); free.MoveTo(new Point(150, 50)); free.MoveTo(new Point(100, 150)); free.Release();
        Press((Button)free.FindName("AddButton"));
        Check(parts != null && free.Taken == null, "a freeform snip has no rectangle to repeat");
    }

    static void Numbers()
    {
        foreach (var (label, next) in new[] { ("1", "2"), ("9", "10"), ("099", "100"), ("A", "B"), ("Z", "AA"), ("z", "aa"), ("Az", "Ba"), ("ZZ", "AAA"), ("Step 9", "Step 10"), ("2b", "2c"), ("★", "★") })
            Same(Numbering.After(label), next, "label after " + label);

        var paper = new CanvasView { Doc = PaintDocument.Blank(400, 100), Tool = Tool.Number };
        string Labels() => string.Join(" ", paper.Doc.Marks.Select(m => m.Text));
        void Click(double x) { paper.Press(new Point(x, 50)); paper.Release(); }
        Click(30); Click(80); Click(130);
        Same(Labels(), "1 2 3", "dots count up");
        paper.Doc.Undo();
        Click(180);
        Same(Labels(), "1 2 3", "an undone dot's number is used again");
        paper.Doc.Change(3, paper.Doc.Layers[3].Mark!.With(m => m.Text = "7"));
        Click(230);
        Same(Labels(), "1 2 7 8", "counting follows a changed label");
        paper.Numbers.Set("C");
        Click(280); Click(330);
        Same(Labels(), "1 2 7 8 C D", "a typed label starts there");
        paper.Tool = Tool.Move;
        paper.Tool = Tool.Number;
        Same(paper.Numbers.Next(paper.Doc.Marks), "1", "picking the tool again starts over");
        paper.Press(new Point(80, 50)); paper.MoveTo(new Point(80, 70)); paper.Release();
        Same((paper.Doc.Marks.Count(), paper.Doc.Layers[2].Mark!.Bounds.Y > 40), (6, true), "dragging a dot moves it instead of adding one");
    }

    static void Files()
    {
        string folder = Directory.CreateTempSubdirectory("SnipPro").FullName;
        try
        {
            var image = Imaging.Render(30, 20, Square(5, Color.FromArgb(128, 255, 0, 0)).Draw);
            Imaging.Save(image, folder + "/a.png");
            var back = Imaging.Load(folder + "/a.png");
            Check(Imaging.Pixels(back).Zip(Imaging.Pixels(image)).All(p => Enumerable.Range(0, 4).All(i => Math.Abs((p.First >>> i * 8 & 255) - (p.Second >>> i * 8 & 255)) <= 1)), "PNG keeps transparency");
            foreach (var ext in new[] { "jpg", "bmp", "gif", "tif" })
            {
                Imaging.Save(image, $"{folder}/a.{ext}");
                back = Imaging.Load($"{folder}/a.{ext}");
                Same((back.PixelWidth, back.PixelHeight, back.DpiX), (30, 20, 96.0), ext + " size");
                if (ext != "tif") Check((At(back, 28, 18) & 0xFF) > 250, ext + " turns transparency white, not black");
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    static void OverlayDrawings()
    {
        var overlay = new OverlayWindow(Noise(600, 400), new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle);
        void Drag(Point a, Point b) { overlay.Press(a); overlay.MoveTo(b); overlay.Release(); }
        Drag(new(50, 40), new(449, 339));
        overlay.SetTool(ShapeKind.Arrow);
        Drag(new(100, 100), new(200, 150));
        overlay.SetTool(Tool.Number);
        overlay.Press(new(300, 100)); overlay.Release();
        overlay.Press(new(350, 100)); overlay.Release();
        overlay.SetTool(null);
        Drag(new(150, 125), new(170, 155));
        Same(overlay.Marks[0].Points[0], new Point(120, 130), "an arrow can be moved after drawing");
        Drag(new(400, 300), new(410, 310));
        var picture = overlay.Compose();
        Same(string.Join(", ", picture.Layers.Select(l => l.Name)), "Background, Arrow, Dot 1, Dot 2", "every drawing arrives in the editor as its own layer");
        // The last drag, on an empty spot, moved the selection by 10,10.
        Same(picture.Layers[1].Mark!.Points[0], new Point(60, 80), "at the right place");
        Same((picture.Width, picture.Height), (400, 300), "on the clean snip");
        Int32Rect? recorded = null;
        bool ready = false;
        overlay.Closed += (_, _) => ready = overlay.KeepDesktop;
        overlay.RecordRequested += (r, _) => recorded = r;
        ((Button)overlay.FindName("RecordButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Same((recorded, ready), ((Int32Rect?)new Int32Rect(60, 50, 400, 300), true), "recording gets the area and keeps hidden editors away");
    }

    static void Pieces()
    {
        var screen = Noise(600, 400);
        var windows = new[] { new WindowInfo(0, new Int32Rect(300, 50, 200, 100), "Front"), new WindowInfo(1, new Int32Rect(20, 30, 150, 120), "Left") };
        var overlay = new OverlayWindow(screen, new Int32Rect(0, 0, 600, 400), windows, SnipMode.Several);
        ((RadioButton)((StackPanel)overlay.FindName("Modes")).Children[4]).IsChecked = true;
        void Drag(Point a, Point b) { overlay.Press(a); overlay.MoveTo(b); overlay.Release(); }
        PaintDocument? result = null;
        overlay.EditRequested += p => result = p;
        overlay.Press(new(350, 100)); overlay.Release();
        overlay.Press(new(50, 50)); overlay.Release();
        Drag(new(200, 200), new(259, 249));
        Drag(new(400, 300), new(420, 320));
        overlay.Press(new(410, 310)); overlay.Release();
        ((Button)overlay.FindName("DoneButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Same(string.Join(", ", result!.Layers.Select(l => l.Name)), "Background, Front, Left, Area", "two windows and an area; the dropped one is gone");
        Same((result.Width, result.Height), (480, 220), "paper around all of them");
        Same(string.Join(" ", result.Marks.Select(m => m.Bounds)), "280,20,200,100 0,0,150,120 180,170,60,50", "where they were on the screen");
        Check(Imaging.Pixels(result.Layers[2].Mark!.Image!).SequenceEqual(Imaging.Pixels(Imaging.Crop(screen, new Int32Rect(20, 30, 150, 120)))), "pixel for pixel");
    }

    /// <summary>Scrolls a made-up page with a fixed header and footer and a moving scrollbar, and puts it together again.</summary>
    static void Stitching()
    {
        const int width = 420, view = 300, head = 40, foot = 24, length = 2137;
        var random = new Random(3);
        var page = Imaging.Render(width, length, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, length));
            for (int y = 12; y < length - 20; y += 22)
            {
                // Paragraphs with long blank stretches, and a repeating table in the middle.
                if (y is > 500 and < 640) continue;
                string line = y is > 900 and < 1300 ? "Same row    100    200    300" : string.Join(" ", Enumerable.Range(0, 7).Select(_ => (char)('a' + random.Next(26)) + random.Next(9999).ToString()));
                new Mark { Tool = Tool.Text, Text = line, Color = Colors.Black, Font = new TextStyle("Segoe UI", 13), Points = [new Point(10, y)] }.Draw(dc);
            }
        });
        var bars = Noise(width, head + foot);
        BitmapSource View(int top) => Imaging.Render(width, view, dc =>
        {
            dc.DrawImage(page, new Rect(0, head - top, width, length));
            dc.DrawImage(Imaging.Crop(bars, new Int32Rect(0, 0, width, head)), new Rect(0, 0, width, head));
            dc.DrawImage(Imaging.Crop(bars, new Int32Rect(0, head, width, foot)), new Rect(0, view - foot, width, foot));
            dc.DrawRectangle(Brushes.Gray, null, new Rect(width - 12, head + top / 10, 12, 30));
        });
        int middle = view - head - foot, end = length - middle, at = 0;
        var stitcher = new Stitcher(View(0), 24);
        Check(!stitcher.Add(View(0)), "nothing moved, nothing added");
        while (at < end)
        {
            at = Math.Min(end, at + 100);
            Check(stitcher.Add(View(at), 100), $"step to {at} fits on");
        }
        Check(!stitcher.Add(View(at), 100), "the bottom is noticed");
        var result = stitcher.Result;
        Same(result.PixelHeight, head + length + foot, "the whole page once, with one header and one footer");
        if (result.PixelHeight == head + length + foot)
        {
            var body = Imaging.Pixels(Imaging.Crop(result, new Int32Rect(0, head, width - 24, length)));
            Check(body.SequenceEqual(Imaging.Pixels(Imaging.Crop(page, new Int32Rect(0, 0, width - 24, length)))), "every row is right");
        }
        Check(!new Stitcher(View(0), 24).Add(Noise(width, view), 100), "an unrelated picture is refused");

        // Text that is smoothed differently once the page has moved, under a header with plain edges.
        BitmapSource Soft(int top, double blur) => Imaging.Render(width, view, dc =>
        {
            dc.DrawImage(page, new Rect(blur, head - top + blur, width, length));
            dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, width, head));
            new Mark { Tool = Tool.Text, Text = "Header", Color = Colors.White, Points = [new Point(8, 4)] }.Draw(dc);
        }, smooth: true);
        stitcher = new Stitcher(Soft(0, 0), 24);
        Check(stitcher.Add(Soft(98, 0.3)) && stitcher.LastStep == 98, $"softer text still fits on: {stitcher.LastStep}");
    }

    static void Overlay()
    {
        var desktop = new Int32Rect(0, 0, 1200, 500);
        var screen = Noise(1200, 500);
        var overlay = new OverlayWindow(screen, desktop, [], SnipMode.Rectangle);
        foreach (var r in new[] { new Int32Rect(101, 53, 473, 319), new Int32Rect(0, 0, 1200, 500), new Int32Rect(1199, 499, 1, 1) })
        {
            overlay.Select(r.ToRect());
            var snip = overlay.Compose().Flatten();
            Same((snip.PixelWidth, snip.PixelHeight), (r.Width, r.Height), "snip size");
            Check(Imaging.Pixels(snip).SequenceEqual(Imaging.Pixels(Imaging.Crop(screen, r))), $"snip {r} equals the screen pixel for pixel");
        }
        // A dialog can take the mouse in the middle of a drag, and then the button release never arrives.
        overlay.Select(new Rect(0, 0, 300, 200));
        var surface = (UIElement)overlay.FindName("Surface");
        var actionBar = (UIElement)overlay.FindName("ActionBar");
        surface.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Check(actionBar.Visibility == Visibility.Collapsed, "toolbars hide during a drag");
        surface.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.LostMouseCaptureEvent });
        Check(actionBar.Visibility == Visibility.Visible, "toolbars return when something else takes the mouse");
        overlay.Close();

        // Every monitor, and all of them together: both toolbars have to be on screen.
        var all = Native.VirtualScreen;
        overlay = new OverlayWindow(Imaging.Render(all.Width, all.Height, _ => { }), all, [], SnipMode.Rectangle);
        foreach (var area in System.Windows.Forms.Screen.AllScreens.Select(m => new Rect(m.Bounds.X - all.X, m.Bounds.Y - all.Y, m.Bounds.Width, m.Bounds.Height)).Append(new Rect(0, 0, all.Width, all.Height)))
        {
            overlay.Select(area);
            foreach (var name in new[] { "ToolBar", "ActionBar" })
            {
                var bar = (FrameworkElement)overlay.FindName(name);
                var at = new Rect(new Point(Canvas.GetLeft(bar), Canvas.GetTop(bar)), bar.DesiredSize);
                Check(bar.Visibility == Visibility.Visible && at.Width > 30 && new Rect(0, 0, all.Width, all.Height).Contains(at), $"{name} for {area}: {bar.Visibility} {at}");
            }
        }
        if (Shots != null) Shot((FrameworkElement)overlay.Content, new Size(all.Width, all.Height), Shots + "/all.png", Brushes.Black);
        overlay.Close();
    }

    static void Ocr()
    {
        var page = Imaging.Render(500, 80, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 500, 80));
            new Mark { Tool = Tool.Text, Text = "Invoice total 1234", Color = Colors.Black, Font = new TextStyle("Segoe UI", 22), Points = [new Point(20, 20)] }.Draw(dc);
        });
        string? text = Task.Run(() => ImageActions.ReadText(page)).Result;
        if (text == null) Console.WriteLine("note: no OCR language installed, text recognition not checked");
        else Check(text.Contains("Invoice") && text.Contains("1234"), $"OCR read '{text}'");
    }

    /// <summary>Which key presses SnipPro keeps from Windows. The hook itself is not started here.</summary>
    static void PrintKey()
    {
        int snips = 0;
        var keys = new KeyCatcher(Native.VkSnapshot, () => snips++);
        string Press(bool down, uint key = Native.VkSnapshot, bool combined = false) => $"{keys.Takes(key, down, combined)} {snips}";
        Same(Press(true), "True 1", "PrtScn starts a snip");
        Same(Press(true), "True 1", "holding it starts no second one");
        Same(Press(false), "True 1", "and Windows does not see it released either");
        Same(Press(false), "False 1", "a release that was never pressed is not ours");
        Same((Press(true, combined: true), Press(false)), ("False 1", "False 1"), "Alt+PrtScn, Win+PrtScn stay with Windows");
        Same((Press(true, 0x41), Press(false, 0x41)), ("False 1", "False 1"), "so do all other keys");
        Same(Press(true), "True 2", "the next press works again");
    }

    /// <summary>Choosing the keys that start a snip.</summary>
    static void ChosenKeys()
    {
        var read = (string text) => Shortcut.Parse(text)?.ToString();
        foreach (var text in new[] { "PrtScn", "Ctrl+PrtScn", "Ctrl+Shift+PrtScn", "Alt+PrtScn", "Ctrl+Shift+S", "Ctrl+Alt+1", "Win+Shift+X", "F9", "Shift+F24", "Pause" }) Same(read(text), text, "saved keys come back");
        foreach (var text in new[] { null, "", "+", "S", "Ctrl+C", "Shift+7", "Alt+F4", "Ctrl+", "Hyper+F9", "Ctrl+Shift+Space", "None", "44" }) Same(read(text!), null, $"\"{text}\" is no choice");
        Same(string.Join(" ", Shortcut.Defaults.Select(d => d.ToString())), "PrtScn Ctrl+PrtScn Ctrl+Shift+PrtScn", "without a choice");

        Shortcut? used = null;
        bool free = false;
        var dialog = new ShortcutDialog(Shortcut.PrintScreen, keys => { used = keys; return free; });
        string State() => $"{((TextBlock)dialog.FindName("KeysText")).Text}|{((Button)dialog.FindName("SaveButton")).IsEnabled}|{((TextBlock)dialog.FindName("Problem")).Text != ""}";
        Same(State(), "PrtScn|True|False", "it starts with the keys in use");
        dialog.Show(new Shortcut(System.Windows.Input.ModifierKeys.None, System.Windows.Input.Key.S));
        Same(State(), "S|False|True", "a letter alone is refused");
        dialog.Show(Shortcut.Parse("Ctrl+Shift+S")!.Value);
        Same(State(), "Ctrl+Shift+S|True|False", "with two others it is fine");
        Press((Button)dialog.FindName("SaveButton"));
        Same((State(), used), ("Ctrl+Shift+S|True|True", Shortcut.Parse("Ctrl+Shift+S")), "taken keys are reported, and the dialog stays");
        Check(!((Button)new ShortcutDialog(null, _ => true).FindName("SaveButton")).IsEnabled, "nothing to save yet");
        Lang.Use("de");
        dialog.Show(used!.Value);
        Same(State(), "Strg+Umschalt+S|True|False", "with the names on the keyboard");
        Lang.Use("en");
    }

    static MessageDialog LongestMessage() => new(Lang.T("This project still holds what lies under the redacted areas. Anyone who opens it can move them away."), MessageBoxImage.Warning, Lang.T("Make permanent"), Lang.T("Keep editable"), Lang.T("Cancel"));

    static void Messages()
    {
        MessageDialog Ask() => new("Delete my_long_file.png?", MessageBoxImage.None, "Keep it", "Delete");
        List<Button> Buttons(MessageDialog dialog) => [.. ((Panel)dialog.FindName("Buttons")).Children.OfType<Button>()];
        for (int i = 0; i < 2; i++)
        {
            var dialog = Ask();
            Press(Buttons(dialog)[i]);
            Same(dialog.Pressed, i, "the pressed button is known");
        }
        var left = Ask();
        Check(Buttons(left)[0].IsDefault && !Buttons(left).Any(b => b.IsCancel), "Enter takes the first button, and Esc none, because the last one may delete something");
        Same(((TextBlock)left.FindName("Words")).Text, "Delete my_long_file.png?", "underscores stay");
        left.Close();
        Same(left.Pressed, -1, "closing it is no answer");
    }

    static void PickedColors()
    {
        Same(Native.FromColorRef(0x563412), (Color?)Color.FromRgb(0x12, 0x34, 0x56), "screen color uses COLORREF channel order");
        Same(Native.FromColorRef(uint.MaxValue), null, "failed screen read preserves the current color");
        var editor = new EditorWindow();
        var paper = (CanvasView)editor.FindName("Paper");
        foreach (var tool in new[] { Tool.Brush, Tool.Pencil, Tool.Calligraphy, Tool.Airbrush, Tool.Highlighter, Tool.Shape, Tool.Eraser })
        {
            paper.Tool = tool;
            double initial = paper.StrokeSize;
            Check(editor.ResizeStroke(120) && paper.StrokeSize == initial + 1, $"{tool} grows by one pixel");
            Check(editor.ResizeStroke(-120) && paper.StrokeSize == initial, $"{tool} shrinks by one pixel");
        }
        paper.Tool = Tool.Brush;
        paper.StrokeSize = 33;
        paper.LayoutTransform = new ScaleTransform(2, 2);
        Same(editor.BrushDiameter, 66.0, "brush footprint follows canvas zoom");
        paper.Tool = Tool.Airbrush;
        Same(editor.BrushDiameter, 132.0, "spray size is its radius");
        var preview = (BrushPreview)editor.FindName("BrushRing");
        preview.Set(new Point(47, 42), 33);
        LayOut(preview, new Size(100, 100));
        var ring = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
        ring.Render(preview);
        var pixels = Imaging.Pixels(ring);
        Check(pixels[42 * 100 + 30] != 0 && pixels[42 * 100 + 63] != 0 &&
              pixels[25 * 100 + 47] != 0 && pixels[58 * 100 + 47] != 0, "33 px ring is centered at the pointer");
        Check(!preview.IsHitTestVisible && pixels[42 * 100 + 38] == 0, "ring leaves the artwork visible and clickable");
        preview.Clear();
        paper.Tool = Tool.Move;
        Check(!editor.ResizeStroke(120), "move keeps normal scrolling");
        editor.Close();
        // Every seventh step of each part, with both ends of the range.
        var parts = Enumerable.Range(0, 37).Select(i => (byte)(i * 7)).Append((byte)255).ToList();
        foreach (var color in from r in parts from g in parts from b in parts select Color.FromRgb(r, g, b))
        {
            var (hue, saturation, brightness) = ColorPicker.Split(color);
            if (ColorPicker.Mix(hue, saturation, brightness) == color) continue;
            Check(false, $"{color} became {ColorPicker.Mix(hue, saturation, brightness)}");
            break;
        }
        Same(ColorPicker.Mix(360, 1, 1), Colors.Red, "the bar ends where it starts");
        foreach (var code in new[] { "#1A2B3C", "1a2b3c", " #1A2B3C " }) Same(ColorPicker.Read(code), (Color?)Color.FromRgb(0x1A, 0x2B, 0x3C), $"\"{code}\" is a color");
        foreach (var code in new[] { "", "#", "#12345", "#1234567", "red", "#12 456", "-12345" }) Same(ColorPicker.Read(code), null, $"\"{code}\" is none");

        var picker = new ColorPicker(Color.FromArgb(90, 0x12, 0x34, 0x56));
        LayOut((FrameworkElement)picker.Content, new Size(340, 420));
        T Find<T>(string name) => (T)picker.FindName(name);
        Same((picker.Color, Find<TextBox>("CodeBox").Text), (Color.FromRgb(0x12, 0x34, 0x56), "#123456"), "it starts with the color in use");
        Find<TextBox>("CodeBox").Text = "#00FF0";
        Check(!Find<Button>("OkButton").IsEnabled, "half a code can't be used");
        Find<TextBox>("CodeBox").Text = "00ff00";
        Same((picker.Color, Find<Slider>("HueBar").Value, Find<TextBox>("CodeBox").Text, Find<Button>("OkButton").IsEnabled), (Colors.Lime, 120.0, "00ff00", true), "a typed code moves the bar and stays as it was typed");
        var shades = Find<FrameworkElement>("Shades");
        picker.Follow(shades, new Point(-20, shades.ActualHeight / 2));
        Same((picker.Color, Find<Slider>("HueBar").Value), (Color.FromRgb(128, 128, 128), 120.0), "beside the field it stays at the edge, and gray keeps the hue");
        picker.Follow(shades, new Point(shades.ActualWidth, 0));
        Same(picker.Color, Colors.Lime, "so the color comes back");
        var bar = Find<Slider>("HueBar");
        picker.Follow(bar, new Point(bar.ActualWidth / 2, 5));
        Same((picker.Color, Find<TextBox>("CodeBox").Text), (Colors.Cyan, "#00FFFF"), "the bar changes the hue");
    }

    static void Tray()
    {
        string[] Shown(ContextMenu menu) => [.. menu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Select(i => (string)i.Header)];
        var pin = new PinWindow(new PaintDocument(Noise(200, 150)));
        Check(Shown(App.MakeTrayMenu(true)).Contains("Close all pins") && !Shown(App.MakeTrayMenu(true)).Contains("Unlock the pins"), "with a pin it can be closed");
        pin.Lock(true);
        Check(Shown(App.MakeTrayMenu(true)).Contains("Unlock the pins"), "a locked one can be unlocked");
        pin.Close();
        foreach (var other in Application.Current.Windows.OfType<PinWindow>().ToList()) other.Close();
        var menu = App.MakeTrayMenu(true);
        Same(string.Join(", ", Shown(menu)), "New snip, Snip a window, Snip the full screen, Snip the last area, Open editor, Bring back the last card, Start screen, Settings, Exit", "the menu without pins");
        MenuItem Item(string text) => menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == text);
        Same((Item("New snip").FontWeight, Item("Snip the last area").IsEnabled, Item("Bring back the last card").IsEnabled), (FontWeights.SemiBold, App.LastArea != null, true), "what a click on the icon does stands out");
    }

    static void Recording()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        foreach (var screen in screens)
        {
            var bounds = screen.Bounds;
            var point = new System.Drawing.Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            Check(Native.ScreenColor(point) != null, $"eyedropper reads a pixel on {screen.DeviceName}");
        }
        Console.WriteLine($"note: sampled {screens.Length} monitor(s)");
        // A recording moves between threads, and what a thread got from Windows is gone when it ends.
        ScreenCopy? copy = null;
        var maker = new Thread(() => copy = new ScreenCopy(0, 0, 64, 64));
        maker.Start();
        maker.Join();
        using (copy)
        {
            var before = new byte[copy!.Length];
            Array.Fill(before, (byte)0x5A);
            System.Runtime.InteropServices.Marshal.Copy(before, 0, copy.Pixels, before.Length);
            var after = new byte[copy.Length];
            bool taken = copy.Take();
            System.Runtime.InteropServices.Marshal.Copy(copy.Pixels, after, 0, after.Length);
            Check(taken && !after.SequenceEqual(before), "the screen is still copied after the thread that began has ended");
        }
        // A corner of the real screen, kept only for the length of this check.
        var area = new Int32Rect(0, 0, 401, 301);
        string path = Path.Combine(Path.GetTempPath(), $"SnipPro check {Guid.NewGuid():N}.mp4"), wav = path + ".wav";
        try
        {
            var clock = new RecordClock();
            var recorder = new Recorder(area, path, clock);
            using var track = SoundTrack.Create(wav);
            SoundCapture? heard = null;
            // What the speakers play right now is not kept either. A computer without speakers has nothing to listen to.
            try { heard = new SoundCapture(false, track, clock); } catch (System.Runtime.InteropServices.COMException e) { Console.WriteLine($"note: no sound to record here: {e.Message}"); }
            var before = Imaging.Pixels(Imaging.Crop(Native.GrabScreen(area), new Int32Rect(0, 0, 400, 300)));
            var run = Task.Run(recorder.Run);
            // The clock starts with the encoder, which needs a moment on a slow computer.
            for (int i = 0; i < 100 && recorder.Elapsed.TotalSeconds < 0.8; i++) Thread.Sleep(50);
            clock.Pause();
            Thread.Sleep(700);
            Check(recorder.Elapsed.TotalSeconds < 1.2, $"the time stands still during a pause: {recorder.Elapsed}");
            clock.Run();
            for (int i = 0; i < 100 && recorder.Elapsed.TotalSeconds < 1.5; i++) Thread.Sleep(50);
            var recorded = recorder.Elapsed;
            recorder.Stop();
            Check(run.Wait(10_000), "recording finishes after Stop");
            heard?.Dispose();
            Check(track.Samples <= (clock.Now + 0.1) * SoundTrack.Rate, $"the sound has the pause cut out too: {(double)track.Samples / SoundTrack.Rate:0.00} s of {clock.Now:0.00} s");
            var (length, first) = Task.Run(async () =>
            {
                var clip = await Windows.Media.Editing.MediaClip.CreateFromFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                var film = new Windows.Media.Editing.MediaComposition { Clips = { clip } };
                using var shot = await film.GetThumbnailAsync(TimeSpan.Zero, 400, 300, Windows.Media.Editing.VideoFramePrecision.NearestFrame);
                var memory = new MemoryStream();
                await shot.AsStreamForRead().CopyToAsync(memory);
                memory.Position = 0;
                return (clip.OriginalDuration, Imaging.Normalize(BitmapFrame.Create(memory, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
            }).Result;
            Check(recorded.TotalSeconds >= 1.5 && Math.Abs((length - recorded).TotalSeconds) < 0.5, $"video length matches real time: {length} of {recorded}");
            Same((first.PixelWidth, first.PixelHeight), (400, 300), "odd sizes are cut to even");
            double Difference(BitmapSource image) => Imaging.Pixels(image).Zip(before).Average(p => Math.Abs((p.First & 255) - (p.Second & 255)));
            double upright = Difference(first), upsideDown = Difference(Imaging.Transform(first, new ScaleTransform(1, -1)));
            Console.WriteLine($"note: video differs from the screen by {upright:0.0} of 255 (upside down: {upsideDown:0.0})");
            Check(upright <= upsideDown && upright < 25, "video shows the screen the right way up");

            var timed = new Recorder(area, path + ".timed.mp4", limit: TimeSpan.FromSeconds(1));
            try
            {
                var recording = Task.Run(timed.Run);
                Check(recording.Wait(10_000) && timed.Elapsed.TotalSeconds is >= 1 and < 1.5, "recording stops at the requested duration");
            }
            finally
            {
                timed.Stop();
                File.Delete(path + ".timed.mp4");
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(wav);
        }
    }

    // ---- Pictures of the UI, for looking at ----

    static void Shot(FrameworkElement view, Size size, string path, Brush back)
    {
        // The window gives its texts their color, but only once it is open.
        if (view.TryFindResource("TextFillColorPrimaryBrush") is Brush ink) System.Windows.Documents.TextElement.SetForeground(view, ink);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        // Let bindings and resource lookups settle.
        view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        view.UpdateLayout();
        Imaging.Save(Imaging.Render((int)size.Width, (int)size.Height, dc =>
        {
            dc.DrawRectangle(back, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(view) { AutoLayoutContent = false, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }), path);
    }

    static string[] Placeholders(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order()];

    static void Translations()
    {
        var keys = Lang.Load("de").Keys.ToHashSet();
        foreach (var (code, _) in Lang.All.Where(l => l.Code != "en"))
        {
            var texts = Lang.Load(code);
            Check(keys.SetEquals(texts.Keys), $"{code} has the same texts as the others: {string.Join(" | ", keys.Except(texts.Keys).Concat(texts.Keys.Except(keys)))}");
            foreach (var (key, text) in texts)
                Check(text.Trim() != "" && Placeholders(key).SequenceEqual(Placeholders(text)), $"{code}: \"{key}\" became \"{text}\"");
        }

        // Every text the source marks for translation has to be in the files.
        var literal = new System.Text.RegularExpressions.Regex(@"\{local:T '(?<text>[^']*)'|(?<![\w.])(?:T|Bind|Dated)\((?:[^()""]*\? )?""(?<text>[^""]+)""(?: : ""(?<text>[^""]*)"")?");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "src")).Where(f => Path.GetExtension(f) is ".cs" or ".xaml"))
            foreach (System.Text.RegularExpressions.Match match in literal.Matches(File.ReadAllText(file)))
                foreach (System.Text.RegularExpressions.Capture text in match.Groups["text"].Captures) Check(keys.Contains(text.Value), $"{Path.GetFileName(file)}: \"{text.Value}\" is not translated");
        var names = Enum.GetValues<ShapeKind>().Select(Shapes.Name).Concat(EditorWindow.PaletteColors.Select(c => c.Name)).Concat(OverlayWindow.QuickNames)
            .Concat(new[] { Tool.Pencil, Tool.Brush, Tool.Calligraphy, Tool.Highlighter, Tool.Airbrush, Tool.Fill, Tool.Redact }.Select(t => t.ToString())).Concat(["Background", "Layer", "Area", "Cutout", "Picture", "Snip", "Group"]);
        foreach (var name in names) Check(keys.Contains(name), $"the name \"{name}\" is not translated");
        Same(OverlayWindow.QuickNames.Length, OverlayWindow.QuickColors.Length, "each quick color has a name");
    }

    /// <summary>The app and the manifest of its Store package have to name the same things.</summary>
    static void StorePackage()
    {
        var manifest = System.Xml.Linq.XDocument.Load(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "store", "AppxManifest.xml"));
        IEnumerable<string?> All(string element, string attribute) => manifest.Descendants().Where(e => e.Name.LocalName == element).Select(e => (string?)e.Attribute(attribute));
        Same(All("StartupTask", "TaskId").Single(), App.StartupId, "the startup entry");
        Check(ProjectFile.Is(manifest.Descendants().Single(e => e.Name.LocalName == "FileType").Value), "projects open with a double click");
        // The Store names the languages of the manifest.
        Same(string.Join(" ", All("Resource", "Language").Select(l => l!.Split('-')[0]).Order()), string.Join(" ", Lang.All.Select(l => l.Code).Order()), "the languages");
        Check(!App.InPackage, "the self-check does not run in the package");
    }

    static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var todo = new Stack<DependencyObject>([root]);
        while (todo.TryPop(out var item))
        {
            if (!seen.Add(item)) continue;
            yield return item;
            foreach (var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>()) todo.Push(child);
            if (item is Visual) for (int i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++) todo.Push(VisualTreeHelper.GetChild(item, i));
            if (item is FrameworkElement { ContextMenu: { } menu }) todo.Push(menu);
        }
    }

    static void LayOut(FrameworkElement view, Size size)
    {
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        view.UpdateLayout();
    }

    static void ShowOptions(EditorWindow editor, params string[] shown)
    {
        foreach (var name in new[] { "ShapeOptions", "TextOptions", "NumberOptions", "RedactOptions" }) ((UIElement)editor.FindName(name)).Visibility = shown.Contains(name) ? Visibility.Visible : Visibility.Collapsed;
        LayOut((FrameworkElement)editor.Content, new Size(editor.MinWidth - 16, editor.MinHeight - 39));
    }

    /// <summary>The windows with everything in them that can hold a text.</summary>
    static (EditorWindow Editor, OverlayWindow Overlay, Window[] Dialogs) OpenWindows()
    {
        var editor = new EditorWindow();
        // The longest delay makes the bar as wide as it gets.
        Press(((Button)editor.FindName("DelayButton")).ContextMenu.Items.OfType<MenuItem>().Last());
        var paper = (CanvasView)editor.FindName("Paper");
        paper.Doc.Add(new Mark { Tool = Tool.Shape, Points = [new Point(5, 5), new Point(90, 60)] });
        paper.Doc.Add(new Mark { Tool = Tool.Number, Text = "1", Points = [new Point(50, 50), new Point(80, 80)] });
        paper.Pick(1);
        ShowOptions(editor, "ShapeOptions", "TextOptions", "NumberOptions", "RedactOptions");

        // Each of these tools opens the panel with options of its own.
        OverlayWindow Snipping(Tool tool)
        {
            var overlay = new OverlayWindow(Imaging.Render(1152, 648, _ => { }), new Int32Rect(0, 0, 1152, 648), [], SnipMode.Rectangle, canAdd: true);
            overlay.Select(new Rect(200, 60, 500, 420));
            overlay.SetTool(tool);
            foreach (var name in new[] { "ModeBar", "DoneButton" }) ((UIElement)overlay.FindName(name)).Visibility = Visibility.Visible;
            LayOut((FrameworkElement)overlay.Content, new Size(1152, 648));
            return overlay;
        }
        var overlay = Snipping(Tool.Number);

        var dialog = new ResizeDialog(100, 0);
        ((TextBox)dialog.FindName("WidthBox")).Text = "x";
        LayOut((FrameworkElement)dialog.Content, new Size(340, 420));
        // With the longest of its messages.
        var keys = new ShortcutDialog(new Shortcut(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.Snapshot), _ => false);
        Press((Button)keys.FindName("SaveButton"));
        LayOut((FrameworkElement)keys.Content, new Size(380, 400));
        var cards = new CardWindow();
        cards.Put(new PaintDocument(Noise(300, 200)));
        LayOut((FrameworkElement)cards.Content, new Size(cards.Width, 600));
        var settings = new SettingsWindow();
        LayOut((FrameworkElement)settings.Content, new Size(settings.Width - 16, 620));
        var pin = new PinWindow(new PaintDocument(Noise(300, 200)));
        LayOut((FrameworkElement)pin.Content, new Size(340, 240));
        var message = LongestMessage();
        LayOut((FrameworkElement)message.Content, new Size(700, 400));
        var colors = new ColorPicker(Colors.Teal);
        LayOut((FrameworkElement)colors.Content, new Size(340, 420));
        var tray = new Window { Content = new Grid { ContextMenu = App.MakeTrayMenu(true) } };
        var start = new StartWindow();
        LayOut((FrameworkElement)start.Content, new Size(54, 420));
        var film = FilmEditor(FullReel());
        // With the longest of its notes.
        var save = new ExportDialog(new PaintDocument(FullReel().First, new Film(100, ClipWidth, ClipHeight, [], [])), FullReel());
        var gif = (RadioButton)save.FindName("GifKind");
        gif.IsChecked = true;
        Press(gif);
        LayOut((FrameworkElement)save.Content, new Size(400, 460));
        KeepOne();
        var past = new PastWindow();
        LayOut((FrameworkElement)past.Content, new Size(past.MinWidth - 16, past.MinHeight - 39));
        var record = new OverlayWindow(Imaging.Render(1152, 648, _ => { }), new Int32Rect(0, 0, 1152, 648), [], SnipMode.Rectangle, record: true);
        record.Select(new Rect(200, 60, 500, 420));
        LayOut((FrameworkElement)record.Content, new Size(1152, 648));
        var controls = new RecordingWindow(new Int32Rect(0, 0, 200, 200));
        LayOut((FrameworkElement)controls.Content, new Size(54, 290));
        return (editor, overlay, [dialog, keys, cards, settings, pin, message, colors, tray, Snipping(Tool.Redact), start, film, save, past, record, controls]);
    }

    /// <summary>With a made-up language that puts brackets around all it knows, any text without brackets was forgotten.</summary>
    static void EveryText()
    {
        Lang.Use("en", Lang.Load("de").Keys.ToDictionary(k => k, k => $"⟦{k}⟧"));
        var (editor, overlay, dialogs) = OpenWindows();
        int found = 0;
        foreach (var window in new Window[] { editor, overlay }.Concat(dialogs))
            foreach (var item in Tree(window))
            {
                // The menu of text boxes is made only once, maybe by an earlier test, and reads its texts again when it opens.
                if (item is ContextMenu menu && menu.Items.OfType<MenuItem>().Any(i => i.Command != null)) menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                // Font names stay as they are, and Windows itself names the arrows of scroll bars.
                if (item is ComboBoxItem || item is FrameworkElement { TemplatedParent: ComboBox or ScrollBar }) continue;
                foreach (var text in new object?[]
                {
                    (item as TextBlock)?.Text, (item as ContentControl)?.Content, (item as HeaderedItemsControl)?.Header, (item as FrameworkElement)?.ToolTip,
                    System.Windows.Automation.AutomationProperties.GetName(item), (item as Window)?.Title,
                }.OfType<string>())
                {
                    found++;
                    string rest = System.Text.RegularExpressions.Regex.Replace(text, "SnipPro|px|#[0-9A-F]{6}|Segoe UI|x264|CRF|veryfast", "");
                    // Key names in brackets sit inside texts in brackets.
                    for (int i = 0; i < 2; i++) rest = System.Text.RegularExpressions.Regex.Replace(rest, "⟦[^⟦⟧]*⟧", "");
                    bool known = Lang.All.Any(l => l.Name == text);
                    Check(known || !System.Text.RegularExpressions.Regex.IsMatch(rest, "[A-Za-z]{2}"), $"{window.GetType().Name}: \"{text}\" stays English in every language");
                }
            }
        Check(found > 250, $"the windows were searched: {found} texts");
        Lang.Use("en");
    }

    /// <summary>No text may be cut off in the smallest window, whatever the language.</summary>
    static void Languages()
    {
        foreach (var (code, _) in Lang.All)
        {
            Lang.Use(code);
            var (editor, overlay, dialogs) = OpenWindows();
            foreach (var (window, options) in new (Window, string)[] { (editor, "ShapeOptions"), (editor, "TextOptions"), (editor, "NumberOptions"), (editor, "RedactOptions"), (overlay, "") }.Concat(dialogs.Select(d => (d, ""))))
            {
                if (options != "") ShowOptions(editor, options);
                foreach (var item in Tree((DependencyObject)window.Content).OfType<FrameworkElement>().Where(e => e is TextBlock { Text.Length: > 0, TextTrimming: TextTrimming.None } or AccessText or ButtonBase))
                {
                    for (DependencyObject? up = item; up is FrameworkElement e && up != window.Content; up = VisualTreeHelper.GetParent(up))
                    {
                        if (e is ListBox or CanvasView or ComboBox || e.Visibility != Visibility.Visible) break;
                        if (LayoutInformation.GetLayoutClip(e) is not { } clip || clip.Bounds.Width >= e.ActualWidth - 0.6 && clip.Bounds.Height >= e.ActualHeight - 0.6) continue;
                        Check(false, $"{code}, {window.GetType().Name}: \"{(item as TextBlock)?.Text ?? (item as ContentControl)?.Content ?? item.Name}\" is cut off by {e.GetType().Name} {e.Name} {e.ToolTip} {options}: {clip.Bounds.Size} of {e.RenderSize}");
                        break;
                    }
                }
            }
            var settings = dialogs.OfType<SettingsWindow>().Single();
            for (int tab = 0; tab < settings.Sections.Items.Count; tab++)
            {
                settings.Sections.SelectedIndex = tab;
                LayOut((FrameworkElement)settings.Content, new Size(settings.Width - 16, settings.Height - 39));
                Check(settings.SaveButton.ActualWidth >= 100 && settings.CancelButton.ActualWidth >= 100, $"{code} settings tab {tab} actions visible");
            }
            // The longest hints of the status bar, in a window of the usual size.
            LayOut((FrameworkElement)editor.Content, new Size(editor.Width - 16, editor.Height - 39));
            var hint = (TextBlock)editor.FindName("HintStatus");
            var bar = (FrameworkElement)hint.Parent;
            foreach (var text in new[]
            {
                Lang.T("Saved as one flat picture. To edit the pieces later, also save a SnipPro project ({0})", Lang.Keys("Ctrl+Shift+S")),
                Lang.T("“{0}” is partly erased now. You can still move it, but no longer edit its text, shape or color. Undo brings that back.", Lang.T("Rounded rectangle")),
            })
            {
                var free = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = hint.FontSize, FontFamily = hint.FontFamily, Language = hint.Language };
                free.Measure(new Size(LayoutInformation.GetLayoutSlot(hint).Width, double.PositiveInfinity));
                Check(free.DesiredSize.Height <= bar.ActualHeight, $"{code}: hint needs {free.DesiredSize.Height:0} of {bar.ActualHeight:0} px in {LayoutInformation.GetLayoutSlot(hint).Width:0} px: {text}");
            }
        }
        Lang.Use("en");

        // An open editor follows at once. The document itself keeps its English names.
        var open = new EditorWindow();
        var paper = (CanvasView)open.FindName("Paper");
        paper.Doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Arrow, Points = [new Point(5, 5), new Point(50, 50)] });
        paper.Doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Arrow, Points = [new Point(9, 9), new Point(50, 50)] });
        paper.Doc.Add(new Mark { Tool = Tool.Number, Text = "7", Points = [new Point(50, 50), new Point(80, 80)] });
        paper.Doc.Add(new Mark { Tool = Tool.Text, Text = "Arrow", Points = [new Point(9, 90)] });
        string Undo() => (string)((Button)open.FindName("UndoButton")).ToolTip;
        string Layers() => string.Join(", ", ((ListBox)open.FindName("LayerList")).Items.Cast<object>().Select(row => row.GetType().GetProperty("Name")!.GetValue(row)));
        Same(Undo(), "Undo (Ctrl+Z)", "English tooltip");
        Lang.Use("de");
        Same(Undo(), "Rückgängig (Strg+Z)", "German tooltip with German key names");
        Same(Layers(), "Arrow (3), Punkt 7, Pfeil (2), Pfeil, Hintergrund", "German layer names, but the user's own text stays");
        Same(paper.Doc.Layers[2].Name, "Arrow (2)", "the document stays neutral");
        Check(open.Title.Contains("Unbenannt"), "German title: " + open.Title);
        Same(Lang.Percent(0.5).Replace('\u00A0', ' '), "50 %", "German percent");
        Lang.Use("tr");
        Same(Lang.Percent(0.5), "%50", "Turkish percent");
        Lang.Use("xx");
        Same((Lang.Current.Code, Undo()), ("en", "Undo (Ctrl+Z)"), "an unknown language gives English");
    }

    /// <summary>Letters in the icon font, or icons in a text font, show up as empty boxes.</summary>
    static void ReadableFonts()
    {
        static bool IsIcon(string text) => text.All(c => c is >= '\uE000' and <= '\uF8FF');
        // Windows 11 and Windows 10 each have an icon font of their own.
        var fonts = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }.Select(name => new Typeface(name).TryGetGlyphTypeface(out var font) ? font : throw new Exception(name)).ToList();
        var (editor, overlay, dialogs) = OpenWindows();
        int icons = 0, texts = 0, popups = 0;
        foreach (var window in new Window[] { editor, overlay }.Concat(dialogs))
            foreach (var item in Tree(window))
            {
                if (item is TextBlock { Text.Length: > 0 } block && VisualTreeHelper.GetParent(block) != null)
                {
                    bool icon = IsIcon(block.Text);
                    if (icon) icons++; else texts++;
                    Same(block.FontFamily.Source.Contains("Icons"), icon, $"{window.GetType().Name}: font of \"{(icon ? $"U+{(int)block.Text[0]:X4}" : block.Text)}\" is {block.FontFamily.Source}");
                    if (icon) foreach (var font in fonts) Check(font.CharacterToGlyphMap.ContainsKey(block.Text[0]), $"U+{(int)block.Text[0]:X4} is not in {font.FamilyNames.Values.First()}");
                }
                // Tooltips and menus take over the font and size of the element they belong to.
                if (item is FrameworkElement owner && (owner.ToolTip != null || owner.ContextMenu != null))
                {
                    popups++;
                    var (family, size) = (System.Windows.Documents.TextElement.GetFontFamily(owner).Source, System.Windows.Documents.TextElement.GetFontSize(owner));
                    Check(!family.Contains("Icons") && size is >= 12 and <= 14, $"{window.GetType().Name}: the popup of {owner.ToolTip ?? owner} would use {family} {size}");
                }
            }
        // The menu of a text box takes over neither the font of the text nor an earlier language.
        var paper = (CanvasView)editor.FindName("Paper");
        var typed = new TextEntry(paper, new Mark { Tool = Tool.Text, Font = new TextStyle("Wingdings", 96, Bold: true, Italic: true), Points = [new Point(10, 10)] }, 1, _ => { }).Input;
        LayOut((FrameworkElement)editor.Content, new Size(1200, 800));
        var menu = typed.ContextMenu ?? new ContextMenu { Items = { new MenuItem { Command = System.Windows.Input.ApplicationCommands.Copy } } };
        menu.PlacementTarget = typed;
        foreach (var (code, copy) in new[] { ("de", "Kopieren"), ("tr", "Kopyala") })
        {
            Lang.Use(code);
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Same((menu.FontFamily.Source, menu.FontSize, menu.FontWeight, menu.FontStyle), (editor.FontFamily.Source, editor.FontSize, editor.FontWeight, editor.FontStyle), "font of the menu");
            Check(menu.Items.OfType<MenuItem>().Any(i => (string)i.Header == copy), $"{code}: {string.Join(", ", menu.Items.OfType<MenuItem>().Select(i => i.Header))}");
        }
        Lang.Use("en");
        Check(!((ComboBox)editor.FindName("FontBox")).Items.Cast<string>().Any(f => f.Contains("Icons")), "icon fonts are not offered for text");

        Check(icons > 40 && texts > 40 && popups > 90, $"looked at {icons} icons, {texts} texts and {popups} popups");
    }

    static void RightToLeft()
    {
        Lang.Use("fa");
        var (editor, overlay, dialogs) = OpenWindows();
        foreach (var window in new Window[] { editor, overlay }.Concat(dialogs))
        {
            // The menu of text boxes belongs to Windows.
            foreach (var menu in Tree(window).OfType<ContextMenu>().Where(m => m.Items.OfType<MenuItem>().All(i => i.Command == null))) Same(menu.FlowDirection, FlowDirection.RightToLeft, $"menu in {window.GetType().Name}");
            foreach (var icon in Tree(window).OfType<System.Windows.Shapes.Path>().Where(p => p.TemplatedParent == null && window == editor)) Same(icon.FlowDirection, FlowDirection.LeftToRight, "icons are not mirrored");
        }
        Same(((FrameworkElement)editor.Content).FlowDirection, FlowDirection.RightToLeft, "the editor is mirrored");
        ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().First(b => (Tool)b.Tag == Tool.Redact).IsChecked = true;
        LayOut((FrameworkElement)editor.Content, new Size(1280, 820));
        // The style of Windows would put them on the wrong side.
        foreach (var choice in ((StackPanel)editor.FindName("Covers")).Children.OfType<RadioButton>()) Same(VisualTreeHelper.GetOffset(choice).X, 0.0, $"{choice.Content} starts where the line starts");
        Same(((FrameworkElement)editor.FindName("Paper")).FlowDirection, FlowDirection.LeftToRight, "but not the picture");
        Same(((FrameworkElement)overlay.FindName("Surface")).FlowDirection, FlowDirection.LeftToRight, "nor the frozen screen");
        Check(((TextBlock)editor.FindName("SizeStatus")).Text.StartsWith('\u200E'), "sizes keep width before height");
        Lang.Use("en");

        // Persian and Arabic on a picture: inside its box, and the full stop at the left end of the line.
        var stop = new Mark { Tool = Tool.Text, Text = "سلام دنیا.", Color = Colors.Red, Font = new TextStyle("Segoe UI", 40), Points = [new Point(30, 20)] };
        var plain = stop.With(m => m.Text = "سلام دنیا");
        Rect Ink(Mark mark) => Imaging.Trim(Imaging.Render(400, 120, mark.Draw)) is { } ink ? new Rect(ink.At.X, ink.At.Y, ink.Image.PixelWidth, ink.Image.PixelHeight) : Rect.Empty;
        Check(!Ink(stop).IsEmpty && Rect.Inflate(stop.Bounds, 2, 2).Contains(Ink(stop)), $"Persian text {Ink(stop)} stays in its box {stop.Bounds}");
        Check(Math.Abs(stop.Bounds.Right - Ink(stop).Right - (plain.Bounds.Right - Ink(plain).Right)) < 1.5, "the first word stays at the right edge, so the full stop went to the left");
    }

    /// <summary>Lets the program run on for a while.</summary>
    static void Wait(double time)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(time) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    static void Cards()
    {
        foreach (var (spring, least, most) in new[] { (Motion.Lively, 1.03, 1.06), (Motion.Calm, 1.001, 1.02) })
        {
            var way = Enumerable.Range(0, 101).Select(i => spring.Ease(i / 100.0)).ToList();
            Same((way[0], way[100]), (0.0, 1.0), "a spring goes from start to end");
            Check(way.Max() > least && way.Max() < most, $"it goes a little too far: {way.Max()}");
            Check(Math.Abs(way[99] - 1) < 0.005, $"it does not jump at the end: {way[99]}");
        }

        var cards = new CardWindow();
        Check(!cards.CanBringBack, "nothing to bring back at first");
        var pictures = Enumerable.Range(1, 4).Select(i => new PaintDocument(Noise(100 * i, 80))).ToList();
        foreach (var picture in pictures) cards.Put(picture);
        string Widths() => string.Join(" ", cards.Cards.Select(c => c.Picture.Width));
        Same(Widths(), "400 300 200", "the newest card is on top, the oldest went when there was no more room");
        cards.Cards.ElementAt(1).Press(System.Windows.Input.Key.Delete, 0);
        Same(Widths(), "400 200", "Del closes a card");
        Check(cards.Cards.All(c => c.RenderTransform.Value.IsIdentity), "the others are in their places");

        cards.HideCards();
        Check(cards.AreHidden && cards.Cards.Count() == 2, "hidden cards are kept");
        cards.ShowAgain();
        Check(!cards.AreHidden, "and come back");

        var card = cards.Cards.First();
        card.Say("Saved", keep: true);
        Check(card.Press(System.Windows.Input.Key.Delete, 0) && Widths() == "400 200", "no keys while it says something");
        Wait(Motion.Message + 200);
        Same(Widths(), "400 200", "a card can be kept after its message");
        card.Say("Saved", keep: false);
        Wait(Motion.Message + 200);
        Same(Widths(), "200", "otherwise it goes");
        cards.Cards.First().Leave();
        Check(cards.CanBringBack && !cards.Cards.Any(), "the last one can be brought back");

        // The last card may go by itself while the cards are hidden.
        cards.Put(pictures[0]);
        cards.HideCards();
        cards.Cards.First().Leave();
        cards.Put(pictures[1]);
        var stack = (FrameworkElement)((Panel)cards.Content).Children[0];
        Check(!cards.AreHidden && stack.Visibility == Visibility.Visible && stack.RenderTransform.Value.IsIdentity, "the next one is in sight");
    }

    /// <summary>A card that nobody points at rests, fades and goes.</summary>
    static void CardTime()
    {
        var (rest, fade) = (Motion.Rest, Motion.Fade);
        (Motion.Rest, Motion.Fade) = (500, 500);
        try
        {
            var (one, two) = (new PaintDocument(Noise(100, 80)), new PaintDocument(Noise(200, 80)));
            var cards = new CardWindow();
            string Widths() => string.Join(" ", cards.Cards.Select(c => c.Picture.Width));
            cards.Put(one);
            Wait(600);
            Same(Widths(), "100", "without animations it stays solid for the whole time");
            cards.Put(two);
            Wait(650);
            Same(Widths(), "200", "a new card does not keep the older one");
            Wait(650);
            Check(!cards.Cards.Any() && cards.CanBringBack, "all are gone, but the last can be brought back");

            Motion.Forced = true;
            var card = cards.Put(one);
            double Solid() => (double)card.GetAnimationBaseValue(UIElement.OpacityProperty);
            Same(Solid(), 1.0, "at first it rests");
            Wait(700);
            Same((Widths(), Solid()), ("100", 0.0), "then it fades");
            cards.HideCards();
            Same(Solid(), 1.0, "cards that are put away for later are solid again");
            Wait(900);
            Same(Widths(), "100", "and wait there");
            cards.ShowAgain();
            Wait(300);
            Same((Widths(), Solid()), ("100", 1.0), "back in sight the time starts anew");
            Wait(900);
            Same(Widths(), "", "until it is over");
        }
        finally { (Motion.Rest, Motion.Fade, Motion.Forced) = (rest, fade, false); }
    }

    /// <summary>Nothing of what lies below a redacted area may come out, whichever way a picture leaves.</summary>
    static void Redact()
    {
        const int Black = unchecked((int)0xFF000000);
        var secret = Noise(200, 160);
        Mark Area(Cover cover, double x, double y, double right, double bottom) => Mark.Redaction(cover, new Point(x, y)).With(m => m.Points[1] = new Point(right, bottom));
        static int[] Inside(BitmapSource image, Int32Rect r) => Imaging.Pixels(Imaging.Crop(image, r));
        // Rare colors of the noise, so one of them in a picture means that something came through.
        bool Shows(BitmapSource image, Int32Rect r) => Inside(image, r).Intersect(Inside(secret, r)).Count() > 2;
        var hidden = new Int32Rect(20, 30, 71, 51);

        // Solid, with everything set to see-through that can be.
        var doc = new PaintDocument(secret);
        doc.Add(Area(Cover.Solid, 20.4, 30.6, 90.2, 80.3).With(m => (m.Opacity, m.Color) = (0.3, Color.FromArgb(40, 0, 0, 0))));
        doc.SetOpacity(0.5);
        Check(Inside(doc.Flatten(), hidden).All(p => p == Black), "a solid area is plain up to its edges, whatever the opacities say");
        Check(At(doc.Flatten(), 19, 50) == At(secret, 19, 50) && At(doc.Flatten(), 91, 50) == At(secret, 91, 50), "and no larger than whole pixels");
        doc.Change(1, doc.Layers[1].Mark!.Rotated(30, new Point(55, 55)));
        bool Plain(Mark area)
        {
            var flat = Imaging.Pixels(doc.Flatten());
            var within = Enumerable.Range(0, flat.Length).Where(i => area.Frame.Contains(Mark.Spin(new Point(i % doc.Width + .5, i / doc.Width + .5), -area.Angle, Mark.Middle(area.Frame)))).ToList();
            return within.Count > 3000 && within.All(i => flat[i] == Black);
        }
        Check(doc.Layers[1].Mark!.Angle != 0 && Plain(doc.Layers[1].Mark!), "also when it is turned");
        doc.Scale(300, 240);
        Check(Plain(doc.Layers[1].Mark!), "and when the picture gets another size");
        doc.Rotate(20, Colors.White);
        Check(Plain(doc.Layers[1].Mark!), "or is turned as a whole");
        var last = doc.Layers[1].Mark!;
        doc.MergeDown();
        Check(doc.Layers.Count == 1 && Plain(last), "merging makes it part of the background");

        // Pixelated and blurred, also on a picture that is see-through.
        foreach (var cover in new[] { Cover.Pixelate, Cover.Blur })
            foreach (bool clear in new[] { false, true })
            {
                doc = new PaintDocument(clear ? Imaging.Render(200, 160, dc => { dc.PushOpacity(0.5); dc.DrawImage(secret, new Rect(0, 0, 200, 160)); }) : secret);
                doc.Add(Area(cover, 20.4, 30.6, 90.2, 80.3));
                var seen = Inside(doc.Flatten(), hidden);
                Check(seen.All(p => p >>> 24 == 255), $"{cover} lets nothing through{(clear ? " on a see-through picture" : "")}");
                Check(!Shows(doc.Flatten(), hidden) && (cover == Cover.Blur || seen.Distinct().Count() <= 5 * 4), $"{cover} leaves a few mixed colors: {seen.Distinct().Count()}");
                Check(seen.Average(p => p & 255) is > 100 and < 220, $"which are the average of what is below: {seen.Average(p => p & 255):0}");
            }
        // It follows what is below it.
        doc = PaintDocument.Blank(200, 160);
        doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Outline = false, Fill = Colors.Red, Color = Colors.Red, Points = [new Point(0, 0), new Point(100, 160)] });
        doc.Add(Area(Cover.Pixelate, 20, 20, 80, 80));
        Same(At(doc.Flatten(), 50, 50), Red, "it takes its colors from below");
        doc.Change(1, doc.Layers[1].Mark!.With(m => m.Fill = Colors.Blue));
        Same(At(doc.Flatten(), 50, 50), Blue, "and follows a change there");
        doc.ActiveIndex = 2;
        for (int i = 0; i < 40; i++) doc.DuplicateLayer();
        Same(At(doc.Flatten(), 50, 50), Blue, "forty on top of each other are no trouble");

        // Copying a picked picture that an area lies on.
        var paper = new CanvasView { Doc = PaintDocument.Blank(300, 260), Tool = Tool.Move };
        paper.Doc.Add(Mark.Picture(secret, default));
        paper.Doc.Add(Area(Cover.Solid, 20, 30, 91, 81));
        paper.Pick(1);
        Check(paper.Copy() is { PixelWidth: 200, PixelHeight: 160 } copied && !Shows(copied, hidden) && At(copied, 5, 5) == At(secret, 5, 5), "a picked picture is copied with the area on it");
        Check(paper.CopyElements() == null, "and only as a picture, because its elements could be taken apart");
        paper.Pick(2);
        Check(paper.CopyElements() != null, "the area alone stays an element");
        paper.Tool = Tool.Eraser;
        paper.Press(new Point(50, 50)); paper.MoveTo(new Point(80, 70)); paper.Release();
        Check(paper.Doc.Layers[2].Mark!.IsCover && !Shows(paper.Doc.Flatten(), hidden), "the eraser does not touch it");

        // Taking a selected area away, which holds what lies under the redacted one.
        foreach (var cover in Enum.GetValues<Cover>())
        {
            paper = new CanvasView { Doc = new PaintDocument(secret), Tool = Tool.Move };
            paper.Doc.Add(Area(cover, 20, 30, 91, 81));
            paper.Tool = Tool.Select;
            paper.Press(new Point(10, 25)); paper.MoveTo(new Point(70, 70)); paper.Release();
            paper.Press(new Point(40, 50)); paper.MoveTo(new Point(140, 120)); paper.Release();
            paper.Commit();
            var taken = paper.Doc.Layers[^1].Mark!;
            // Moved by 100 and 70, so the covered part begins at 120, 100.
            var there = Inside(paper.Doc.Flatten(), new Int32Rect(120, 100, 50, 40));
            Check(taken.IsPicture && there.Intersect(Inside(secret, new Int32Rect(20, 30, 50, 40))).Count() <= 2, $"a dragged area keeps what it shows ({cover})");
            Check(At(paper.Doc.Flatten(), 112, 97) == At(secret, 12, 27) && paper.Doc.HasCovers, "and the rest of it moves as always");
            paper = new CanvasView { Doc = new PaintDocument(secret), Tool = Tool.Move };
            paper.Doc.Add(Area(cover, 20, 30, 91, 81));
            paper.Tool = Tool.Select;
            paper.Press(new Point(30, 40)); paper.MoveTo(new Point(60, 60)); paper.Release();
            paper.Delete();
            Check(paper.Doc.HasCovers && paper.Doc.HidesContent, "emptying a part below it does not make it an ordinary picture");
        }

        // Projects.
        static string Json(PaintDocument picture)
        {
            using var zip = new System.IO.Compression.ZipArchive(ProjectFile.Pack(picture));
            using var reader = new StreamReader(zip.GetEntry("picture.json")!.Open());
            return reader.ReadToEnd();
        }
        doc = new PaintDocument(secret);
        Check(Json(doc).Contains("\"Version\": 1"), "projects without redacted areas still open in older copies");
        doc.Add(Mark.Picture(secret, default));
        doc.SetVisible(1, false);
        doc.Add(new Mark { Tool = Tool.Text, Text = "Password", Color = Colors.Red, Font = new TextStyle("Segoe UI", 16), Points = [new Point(25, 40)] });
        doc.Add(new Mark { Tool = Tool.Text, Text = "Beside", Color = Colors.Red, Font = new TextStyle("Segoe UI", 16), Points = [new Point(120, 110)] });
        Check(!doc.HidesContent, "nothing is hidden yet");
        doc.Add(Area(Cover.Solid, 20, 30, 91, 81));
        doc.Add(Area(Cover.Pixelate, 120, 20, 180, 80));
        Check(doc.HidesContent && Json(doc).Contains("\"Version\": 2") && Json(doc).Contains("Password"), "a project holds what is below, and says so");
        var look = Imaging.Pixels(doc.Flatten());
        doc.MakePermanent();
        Check(!doc.HidesContent, "made permanent, there is nothing left below");
        Check(Imaging.Pixels(doc.Flatten()).Zip(look).All(p => Enumerable.Range(0, 4).All(c => Math.Abs((p.First >>> c * 8 & 255) - (p.Second >>> c * 8 & 255)) <= 2)), "and it looks the same");
        var back = ProjectFile.Unpack(ProjectFile.Pack(doc));
        Check(!Json(doc).Contains("Password") && Json(doc).Contains("Beside"), "the covered text is gone, the one beside it is still a text");
        for (int i = 0; i < back.Layers.Count; i++)
            if (back.Layers[i].Mark is not { IsCover: true })
                Check(!Shows(back.PixelsOf(i), hidden) && !Shows(back.PixelsOf(i), new Int32Rect(120, 20, 60, 60)), $"layer {i} ({back.Layers[i].Name}) holds nothing of it");
        Check(back.Layers.Any(l => l is { Visible: false, Mark.Image: not null }) && back.Layers.Any(l => l.Mark is { IsCover: true }), "hidden layers and solid areas stay");
        doc.Undo();
        Check(doc.HidesContent && Json(doc).Contains("Password"), "one step takes it back");
        doc.MakePermanent();
        doc.SetVisible(doc.Layers.Count - 2, false);
        Check(!doc.HasCovers, "an area in a hidden layer hides nothing");
        // The only secret lies in a hidden layer, and a text is covered in part only.
        doc = PaintDocument.Blank(200, 160);
        doc.Add(Mark.Picture(secret, default));
        doc.SetVisible(1, false);
        doc.Add(Area(Cover.Solid, 20, 30, 91, 81));
        Check(doc.HidesContent, "a hidden layer below an area counts too");
        doc.ActiveIndex = 1;
        doc.DeleteLayer();
        Check(!doc.HidesContent, "plain paper does not");
        doc.Add(new Mark { Tool = Tool.Text, Text = "Confidential", Color = Colors.Red, Font = new TextStyle("Segoe UI", 16), Points = [new Point(70, 40)] }, at: 1);
        Check(doc.Layers[1].Name.Contains("Confidential") && doc.HidesContent, "a text is named after what it says");
        doc.MakePermanent();
        Check(doc.Layers.Count == 3 && doc.Layers[1].Mark is { Image: not null, IsText: false } && !Json(doc).Contains("Confidential"), "covered in part, it leaves neither its words nor its name");
        // Words that outlive their text, as the name of a layer.
        Mark Words(double x, double y) => new() { Tool = Tool.Text, Text = "Confidential", Color = Colors.Red, Font = new TextStyle("Segoe UI", 16), Points = [new Point(x, y)] };
        paper = new CanvasView { Doc = PaintDocument.Blank(300, 200), Tool = Tool.Eraser, StrokeSize = 6 };
        paper.Doc.Add(Words(70, 40));
        paper.Press(new Point(150, 50)); paper.MoveTo(new Point(152, 52)); paper.Release();
        paper.Doc.Add(Area(Cover.Solid, 60, 30, 110, 80));
        Check(paper.Doc.Layers[1] is { Name: "Confidential", Mark.IsText: false }, "a partly erased text keeps its name");
        paper.Doc.MakePermanent();
        Check(paper.Doc.Layers.Count == 3 && !Json(paper.Doc).Contains("Confidential"), "but not when it was redacted");
        foreach (bool below in new[] { false, true })
        {
            doc = PaintDocument.Blank(300, 200);
            if (below) doc.AddLayer();
            doc.Add(Words(20, 20), at: 1);
            doc.Add(Area(Cover.Solid, 10, 10, 150, 60));
            doc.Select([.. Enumerable.Range(1, doc.Layers.Count - 1)]);
            doc.MergeDown();
            Check(doc.Layers.Count == 2 && !Json(doc).Contains("Confidential"), $"nor when it was merged with the area: {doc.Layers[1].Name}");
        }
        // What was cropped away is still in a project.
        doc = PaintDocument.Blank(300, 200);
        doc.Add(Words(20, 20));
        doc.Add(Area(Cover.Solid, 10, 10, 150, 60));
        doc.Crop(new Int32Rect(0, 100, 300, 100));
        Check(doc.HidesContent && Json(doc).Contains("Confidential"), "a redacted text beside the paper counts too");
        doc.MakePermanent();
        Check(!doc.HidesContent && !Json(doc).Contains("Confidential"), "and can be deleted for good");
        // Another size, also with other proportions.
        foreach (var (w, h) in new[] { (600, 400), (451, 300), (97, 65), (600, 200), (150, 200), (300, 400), (300, 100) })
            foreach (double turn in new[] { 0.0, 30, 100 })
            {
                var middle = new Point(150, 100);
                foreach (var what in new[]
                {
                    Words(100, 90), Words(100, 90).Rotated(20, middle), Mark.Picture(PaintDocument.Blank(90, 50).Flatten(), new Point(105, 75)).Rotated(45, middle),
                    new Mark { Tool = Tool.Brush, Size = 14, Color = Colors.Red, Points = [new Point(110, 100), new Point(190, 100)] },
                    new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Outline = false, Fill = Colors.Red, Color = Colors.Red, Points = [new Point(110, 75), new Point(190, 125)] },
                })
                {
                    doc = new PaintDocument(Imaging.Render(300, 200, dc => dc.DrawRectangle(Brushes.Blue, null, new Rect(0, 0, 300, 200))));
                    doc.Add(what);
                    // Just large enough, seen along its own sides.
                    var ink = Imaging.Trim(Imaging.Render(300, 200, dc => { dc.PushTransform(new RotateTransform(-turn, 150, 100)); what.Draw(dc); }))!.Value;
                    doc.Add(Area(Cover.Solid, ink.At.X - 1, ink.At.Y - 1, ink.At.X + ink.Image.PixelWidth + 1, ink.At.Y + ink.Image.PixelHeight + 1) is var over && turn != 0 ? over.With(m =>
                    {
                        var center = Mark.Spin(Mark.Middle(over.Frame), turn, middle) - Mark.Middle(over.Frame);
                        (m.Points, m.Angle) = ([.. over.Points.Select(p => p + center)], turn);
                    }) : over);
                    int Out() => Imaging.Pixels(doc.Flatten()).Count(p => (p >> 16 & 255) > 60);
                    Check(Out() == 0, $"covered at first: {what.Describe()} {turn}");
                    doc.Scale(w, h);
                    Check(Out() == 0 && doc.HidesContent, $"{what.Describe()} below an area turned by {turn} stays hidden at {w} x {h}: {Out()}");
                    if (w * 200 == h * 300 && what.IsText) Check(doc.Layers[1].Mark!.IsText, "with the same proportions a text stays a text");
                }
            }
        // Beside the paper, and on a long page where rounding alone is a lot.
        doc = PaintDocument.Blank(300, 200);
        doc.Add(Words(-110, 90));
        doc.Add(Area(Cover.Solid, -112, 88, -8, 115));
        doc.Scale(30, 200);
        Check(Imaging.Pixels(doc.Flatten()).All(p => (p & 255) > 200) && doc.HidesContent, "stretching brings nothing back from beside the paper");
        doc = PaintDocument.Blank(3000, 60);
        doc.Add(Words(20, 20).With(m => m.Text = string.Concat(Enumerable.Repeat("Confidential ", 32))));
        var line = Imaging.Trim(doc.PixelsOf(1))!.Value;
        doc.Add(Area(Cover.Solid, line.At.X - 1, line.At.Y - 1, line.At.X + line.Image.PixelWidth + 1, line.At.Y + line.Image.PixelHeight + 1));
        foreach (var (w, h) in new[] { (1525, 30), (1475, 30), (1485, 30) })
        {
            doc.Scale(w, h);
            Same(Imaging.Pixels(doc.Flatten()).Count(p => (p >> 16 & 255) - (p & 255) > 60), 0, $"nothing sticks out of a long line at {w} x {h}");
            doc.Undo();
        }
        using (var file = new MemoryStream())
        {
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
            using (var writer = new StreamWriter(zip.CreateEntry("picture.json").Open())) writer.Write("""{"Version":4,"Layers":[{"Mark":{"Tool":"Later"}}]}""");
            try { ProjectFile.Unpack(file); Check(false, "a newer project must be refused"); }
            catch (InvalidDataException e) { Same(e.Message, Lang.T("This project was made by a newer SnipPro."), "a newer project says so"); }
        }

        // On the frozen screen.
        var overlay = new OverlayWindow(secret, new Int32Rect(0, 0, 200, 160), [], SnipMode.Rectangle);
        overlay.Select(new Rect(0, 0, 200, 160));
        overlay.SetTool(Tool.Redact);
        void Drag(Point a, Point b) { overlay.Press(a); overlay.MoveTo(b); overlay.Release(); }
        Drag(new(20, 30), new(91, 81));
        overlay.Press(new(150, 100)); overlay.Release();
        Same(overlay.Marks.Count, 1, "a click alone leaves no empty area");
        Check(overlay.Marks[0] is { IsCover: true, Cover: Cover.Solid } && Inside(overlay.Compose().Flatten(), hidden).All(p => p == Black), "drawn on the overlay it is black at first");
        overlay.SetTool(ShapeKind.Arrow);
        Drag(new(100, 100), new(150, 140));
        Check(overlay.Marks[^1].Color != Colors.Black, "the pen keeps its color");
    }

    static void Pins()
    {
        // Places and sizes, without a window.
        var work = new Rect(1920, 0, 1920, 1032);
        Same(PinWindow.First(400, 300, work, 0), new Rect(2680, 366, 400, 300), "a pin starts in the middle at its real size");
        Same(PinWindow.First(400, 300, work, 2).TopLeft, new Point(2728, 414), "the next ones beside it");
        foreach (var (w, h) in new[] { (1920, 1080), (1200, 16000), (16000, 20), (3840, 2160) })
            Check(work.Contains(PinWindow.First(w, h, work, 4)), $"{w} x {h} fits on the screen: {PinWindow.First(w, h, work, 4)}");
        var spot = PinWindow.Around(new Rect(100, 100, 200, 100), 2, new Point(150, 125));
        Same(spot, new Rect(50, 75, 400, 200), "the point below the mouse stays");
        foreach (var (w, h) in new[] { (300, 200), (1, 1), (4, 16000), (16000, 16000), (1200, 16000) })
        {
            double least = PinWindow.Limit(0, w, h), most = PinWindow.Limit(99, w, h);
            Check(least > 0 && least <= most && most <= 5 && Math.Max(w, h) * most <= 30000 && w * most * h * most <= 16.1e6, $"{w} x {h} goes from {least} to {most}");
        }

        // Pulling an edge or a corner. The pin keeps its proportions, and the other side its place.
        var square = new Rect(100, 100, 200, 100);
        Same(PinWindow.Pulled(square, new Vector(1, 0), new Point(300, 150), new Point(400, 900)), (1.5, new Point(100, 150)), "the right side follows the mouse to the right only");
        Same(PinWindow.Pulled(square, new Vector(-1, -1), new Point(100, 100), new Point(200, 150)), (0.5, new Point(300, 200)), "a corner halfway in halves it");
        Same(PinWindow.Pulled(square, new Vector(0, 1), new Point(200, 200), new Point(0, 300)), (2.0, new Point(200, 100)), "the lower side twice as far doubles it");
        Check(PinWindow.Pulled(square, new Vector(1, 1), new Point(300, 200), new Point(0, 0)).Times < 0, "past the other side it would turn over, which the limit prevents");

        var pin = new PinWindow(new PaintDocument(Noise(300, 200)), new Int32Rect(40, 50, 300, 200));
        Same(pin.Spot, new Rect(40, 50, 300, 200), "a pin from the overlay lies where the snip was");
        Check(new PinWindow(new PaintDocument(Noise(300, 200)), new Int32Rect(40, 50, 310, 200)).Spot.Location != new Point(40, 50), "but not with another size");
        LayOut((FrameworkElement)pin.Content, new Size(340, 240));
        var body = (Panel)pin.Content;
        // The border reaches 6 out of the picture, which starts at 20.
        Same((pin.SideAt(new Point(3, 100)), pin.SideAt(new Point(309, 209)), pin.SideAt(new Point(150, 2))), (new Vector(-1, 0), new Vector(1, 1), new Vector(0, -1)), "sides and corners of the border");
        // As if the pointer were on it.
        body.Children[1].IsHitTestVisible = true;
        string Under(double x, double y) => VisualTreeHelper.HitTest(body, new Point(x, y))?.VisualHit is { } hit ? (hit == body.Children[2] ? "edge" : Tree(body.Children[1]).Contains(hit) ? "button" : "picture") : "nothing";
        Same(string.Join(" ", Under(3, 100), Under(-4, -4), Under(21, 21), Under(279, 21), Under(150, 100), Under(150, 198)), "edge edge button button picture edge", "the border does not cover the buttons");
        bool Key(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys held = 0) => pin.Press(key, held);
        Key(System.Windows.Input.Key.Right);
        Key(System.Windows.Input.Key.Up, System.Windows.Input.ModifierKeys.Shift);
        Same(pin.Spot.Location, new Point(41, 40), "arrow keys move it");
        Check(!Key(System.Windows.Input.Key.Left, System.Windows.Input.ModifierKeys.Alt), "not with other keys held");
        pin.ZoomTo(1.05);
        pin.ZoomTo(0.95);
        Same((pin.Zoom, pin.Spot), (1.0, new Rect(41, 40, 300, 200)), "it stops at the actual size on the way, in the same place");
        foreach (double start in Enumerable.Range(3, 60).Select(i => i / 70.0))
        {
            pin.ZoomTo(start);
            pin.ZoomTo(1);
            pin.ZoomTo(1.1);
            if (Math.Abs(pin.Zoom - 1.1) > 1e-9) { Check(false, $"stuck at the actual size after {start}: {pin.Zoom:R}"); break; }
            pin.ZoomTo(1);
        }
        pin.Lock(true);
        Check(pin.Locked && !Key(System.Windows.Input.Key.Delete), "a locked pin takes no keys");
        pin.Lock(false);
        bool closed = false;
        pin.Closed += (_, _) => closed = true;
        Check(Key(System.Windows.Input.Key.Delete) && closed, "Del closes it");
    }

    /// <summary>Each setting works at once and is remembered. Start with Windows is only read here, because it would really be switched.</summary>
    static void Settings()
    {
        var (usual, view) = (Lang.SettingsKey, EditorWindow.View);
        const string own = @"Software\SnipPro self-check";
        Lang.SettingsKey = @"HKEY_CURRENT_USER\" + own;
        try
        {
            EditorWindow.View = Aids.All;
            var (settings, editor, cards) = (new SettingsWindow(), new EditorWindow(), new CardWindow());
            T Find<T>(string name) => (T)settings.FindName(name);
            void Click(CheckBox box) { box.IsChecked = !box.IsChecked; Press(box); settings.Apply().GetAwaiter().GetResult(); }
            Same(settings.Sections.Items.Count, 6, "each settings section has a tab");
            var cancel = new SettingsWindow();
            cancel.ShowRecording(new Int32Rect(0, 0, 3840, 2160));
            Same(cancel.Preset.SelectedIndex, 1, "balanced starts selected");
            Check(cancel.RecordPreview.Text.Contains("1920 × 1080"), "preview of 4K recording at full HD");
            cancel.Preset.SelectedIndex = 4;
            Check(!cancel.Limit.IsEnabled && !cancel.BitRate.IsEnabled && cancel.Encoder.SelectedIndex == 3, "lossless has no scaling or bitrate");
            cancel.Preset.SelectedIndex = 3;
            Check(cancel.Limit.IsEnabled && cancel.Speed.SelectedItem is 8 && cancel.RecordPreview.Text.Contains("0.064 Mbps") && !cancel.RecordPreview.Text.Contains("kB/s"), "tiny preset restores bitrate controls, and promises no size that the processor may miss");
            Press(cancel.MuteSources);
            Check(cancel.MuteSources.Visibility == Visibility.Collapsed, "both sounds are off");
            cancel.Preset.SelectedIndex = 0;
            Check(cancel.Encoder.SelectedIndex == 0 && cancel.Engine.SelectedIndex == 0 && cancel.RecordPreview.Text.Contains("1.5 Mbps"), "the small file plays everywhere");
            Check(RecordingProfile.Presets.All(p => p.Codec is not (VideoCodec.Hevc or VideoCodec.Av1)), "no preset needs an encoder that may not work here");
            cancel.Encoder.SelectedIndex = 2;
            cancel.Offer(VideoCodec.Av1, works: false);
            Check(cancel.QualityNote.Text.Contains("AV1") && !((ComboBoxItem)cancel.Encoder.Items[2]).IsEnabled, "an encoder that does not work here can't be chosen, and the settings say so");
            cancel.Offer(VideoCodec.Av1, works: true);
            Check(cancel.QualityNote.Text == "", "one that works needs no note");
            cancel.Preset.SelectedIndex = 5;
            Check(cancel.RecordPreview.Text.Contains("1280 × 720"), "small recording preview");
            cancel.CardsBox.IsChecked = false;
            cancel.LanguageBox.SelectedIndex = 2;
            Press(cancel.CancelButton);
            Check(App.LeavesCards && Lang.Choice == null && RecordingProfile.Current == RecordingProfile.Balanced, "cancel discards all tabs");
            if (X264.Available)
            {
                settings.Encoder.SelectedIndex = (int)VideoCodec.X264;
                Check(settings.X264Options.Visibility == Visibility.Visible && !settings.BitRate.IsEnabled && settings.Crf.SelectedItem is 24, "CRF controls instead of bitrate");
                settings.Crf.SelectedItem = 21;
                settings.CpuPreset.SelectedItem = "fast";
                settings.KeyInterval.SelectedItem = 120;
                settings.Apply().GetAwaiter().GetResult();
                Same(RecordingProfile.Current, RecordingProfile.Obs with { Crf = 21, Preset = "fast", KeyInterval = 120 }, "save CRF, speed and GOP");
                var advanced = new SettingsWindow();
                Check(advanced.RecordPreview.Text.Contains("CRF 21") && advanced.KeyInterval.SelectedItem is 120 && advanced.CpuPreset.SelectedItem is "fast", "reopen CRF settings");
                advanced.Close();
            }
            else
            {
                RecordingProfile.Current = RecordingProfile.Obs;
                Check(RecordingProfile.Current == RecordingProfile.Windows && settings.Encoder.Items.Count == 4, "without its companion x264 is not offered, and a choice from before does not stop recordings");
            }
            settings.Preset.SelectedIndex = 2;
            settings.Speed.SelectedItem = 25;
            settings.Encoder.SelectedIndex = 1;
            settings.BitRate.SelectedIndex = Array.IndexOf(RecordingProfile.Rates, 3500);
            Same(settings.Preset.SelectedIndex, 6, "manual values become custom");
            settings.Apply().GetAwaiter().GetResult();
            Same(RecordingProfile.Current, new RecordingProfile(1440, 25, 3500, VideoCodec.Hevc), "record settings saved");
            var reopened = new SettingsWindow();
            Same((reopened.Speed.SelectedItem, reopened.Encoder.SelectedIndex), ((object)25, 1), "recording settings restored");
            reopened.Close();
            settings.Encoder.SelectedIndex = 0;
            settings.Preset.SelectedIndex = 1;
            settings.Apply().GetAwaiter().GetResult();
            Same(RecordingProfile.Current, RecordingProfile.Balanced, "restore balanced preset");
            object? Kept(string name) => Microsoft.Win32.Registry.GetValue(Lang.SettingsKey, name, null);
            bool closed = false;
            cards.Closed += (_, _) => closed = true;

            Check(Find<CheckBox>("CardsBox").IsChecked == true, "cards are on at first");
            Click(Find<CheckBox>("CardsBox"));
            Check(!App.LeavesCards && closed && Kept("Cards") is 0, "switched off, also the open cards go");
            Click(Find<CheckBox>("CardsBox"));
            Check(App.LeavesCards, "and on again");

            var magnifier = Find<CheckBox>("MagnifierBox");
            Check(magnifier.IsChecked == true, "selection magnifier is on by default");
            var screen = Noise(600, 400);
            var desktop = new Int32Rect(0, 0, 600, 400);
            var start = new Point(50, 60);
            var shown = new OverlayWindow(screen, desktop, [], SnipMode.Rectangle);
            shown.BeginByKey(start);
            Click(magnifier);
            Check(Kept("SelectionMagnifier") is 0 && ((CheckBox)new SettingsWindow().FindName("MagnifierBox")).IsChecked == false,
                "a reopened settings window shows the magnifier is off");
            var hidden = new OverlayWindow(screen, desktop, [], SnipMode.Rectangle);
            hidden.BeginByKey(start);
            Rect area = new(start, new Size(hidden.Compose().Width, hidden.Compose().Height));
            var plain = new OverlayWindow(screen, desktop, [], SnipMode.Rectangle);
            plain.Select(area);
            int[] OverlayPixels(OverlayWindow overlay) => Imaging.Pixels(Imaging.Render(600, 400, ((Surface)overlay.FindName("Surface")).Paint!));
            var plainPixels = OverlayPixels(plain);
            Check(OverlayPixels(hidden).SequenceEqual(plainPixels), "keyboard selection draws no magnifier while off");
            Check(!OverlayPixels(shown).SequenceEqual(plainPixels), "keyboard selection draws the magnifier while on");
            Click(magnifier);
            Check(App.ShowsSelectionMagnifier && Kept("SelectionMagnifier") is 1, "selection magnifier can be turned back on");

            Check(App.LastArea == null, "no last area at first");
            App.LastArea = new Int32Rect(-1920, 40, 800, 600);
            Same((App.LastArea, Kept("LastArea")), (new Int32Rect(-1920, 40, 800, 600), (object)"-1920,40,800,600"), "the last area is kept");
            App.LastArea = null;
            Check(App.LastArea != null, "a cancelled snip leaves it as it is");
            foreach (var broken in new object[] { "", "1,2,3", "1,2,0,5", "1,2,-3,5", "a,b,c,d", "1,2,3,4,5", "1,2,99999999999,4", 7 })
            {
                Microsoft.Win32.Registry.SetValue(Lang.SettingsKey, "LastArea", broken);
                Check(App.LastArea == null, $"no area: {broken}");
            }

            var boxes = Find<StackPanel>("ViewBoxes").Children.OfType<CheckBox>().ToList();
            Check(boxes.All(b => b.IsChecked == true) && boxes.Count == 5, "every helper has its box");
            Click(boxes[0]);
            Same((EditorWindow.View, Kept("View")), (Aids.All & ~Aids.Rulers, (object)(int)(Aids.All & ~Aids.Rulers)), "rulers off");
            Same(((FrameworkElement)editor.FindName("TopRuler")).Visibility, Visibility.Collapsed, "also in an open editor");
            var doc = ((CanvasView)editor.FindName("Paper")).Doc;
            doc.SetGuides([new Guide(true, 20)]);
            editor.Arrange("NoGuides");
            Same(doc.Guides.Count, 0, "the arrange menu removes the guides");

            var list = Find<ComboBox>("LanguageBox");
            Same((list.Items.Count, list.SelectedIndex), (Lang.All.Length + 1, 0), "the language follows Windows at first");
            list.SelectedIndex = 1 + Array.FindIndex(Lang.All, l => l.Code == "de");
            Check(Lang.Choice == null, "language is a draft");
            settings.Apply().GetAwaiter().GetResult();
            Wait(50);
            Same((Lang.Current.Code, Kept("Language"), settings.Title), ("de", "de", "Einstellungen"), "another language");
            Same((list.SelectedItem, list.Items[0]), ("Deutsch", "Wie Windows"), "the list follows and keeps its choice");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(own, false);
            (Lang.SettingsKey, EditorWindow.View) = (usual, view);
            Lang.Use("en");
        }
    }

    /// <summary>What a program gets when a card is dropped on it.</summary>
    static void HandedOut()
    {
        string usual = ImageActions.TempFolder;
        ImageActions.TempFolder = Directory.CreateTempSubdirectory("SnipPro").FullName;
        try
        {
            var picture = new PaintDocument(Noise(120, 90));
            picture.Add(new Mark { Tool = Tool.Shape, Size = 5, Color = Colors.Red, Points = [new Point(10, 10), new Point(60, 50)] });
            var files = (string[])new CardWindow().Put(picture).Data().GetData(DataFormats.FileDrop)!;
            Check(files.Length == 1 && Path.GetFileName(files[0]).StartsWith("Snip "), "one file with a readable name: " + string.Join(", ", files));
            Check(Imaging.Pixels(Imaging.Load(files[0])).SequenceEqual(Imaging.Pixels(picture.Flatten())), "with the whole picture");

            string busy = ImageActions.TempFile(ImageActions.Png(picture.Flatten()));
            using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.Read)) ImageActions.DeleteTempFiles();
            Check(!File.Exists(files[0]) && File.Exists(busy), "files still being read stay");
            ImageActions.DeleteTempFiles();
            Check(!Directory.EnumerateFileSystemEntries(ImageActions.TempFolder).Any(), "until the next time");
        }
        finally
        {
            Directory.Delete(ImageActions.TempFolder, true);
            ImageActions.TempFolder = usual;
        }
    }

    /// <summary>What keeps Windows from signing out until the user has looked at it.</summary>
    static void Unsaved()
    {
        var editor = new EditorWindow();
        var paper = (CanvasView)editor.FindName("Paper");
        Check(!App.HoldsWork(editor), "an empty editor holds nothing up");
        paper.Doc.Add(new Mark { Tool = Tool.Shape, Size = 5, Color = Colors.Red, Points = [new Point(10, 10), new Point(60, 50)] });
        Check(App.HoldsWork(editor), "a drawing does");
        paper.Doc.MarkSaved();
        Check(!App.HoldsWork(editor), "until it is saved");
        editor.Load(new PaintDocument(Noise(120, 90)));
        Check(App.HoldsWork(editor), "a snip that is nowhere else does, even without a change");
        Check(App.HoldsWork(new RecordingWindow(new Int32Rect(0, 0, 100, 100))), "so does a recording");
        Check(!App.HoldsWork(new CardWindow()) && !App.HoldsWork(new SettingsWindow()), "cards and settings don't");
    }

    /// <summary>Saving over a file. The old one has to survive whatever goes wrong.</summary>
    static void Replacing()
    {
        string folder = Directory.CreateTempSubdirectory("SnipPro").FullName, path = Path.Combine(folder, "a.png");
        byte[] old = [1, 2, 3], other = [4, 5, 6, 7];
        string Now() => string.Join(",", File.ReadAllBytes(path)) + " in " + Directory.GetFiles(folder).Length;
        bool Fails()
        {
            try { Imaging.WriteFile(path, other); return false; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        try
        {
            Imaging.WriteFile(path, old);
            Same(Now(), "1,2,3 in 1", "a new file");
            var born = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetCreationTimeUtc(path, born);
            Imaging.WriteFile(path, other);
            Same((Now(), File.GetCreationTimeUtc(path)), ("4,5,6,7 in 1", born), "a file is replaced, stays the same one to Windows, and nothing is left beside it");

            Imaging.WriteFile(path, old);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Check(Fails(), "a write-protected file is refused");
            Same(Now(), "1,2,3 in 1", "and stays as it was");
            File.SetAttributes(path, FileAttributes.Normal);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(Fails(), "so is one that another program holds");
            Same(Now(), "1,2,3 in 1", "which stays as well");
            // Such a program allows writing, but not the swap.
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) Check(!Fails(), "a file that may only be written to is still saved");
            Same(Now(), "4,5,6,7 in 1", "with nothing left beside it");
        }
        finally { Directory.Delete(folder, true); }
    }

    static void Shoot(string folder, string theme)
    {
        ShootVideo(folder, theme);
        var editor = new EditorWindow();
        var paper = (CanvasView)editor.FindName("Paper");
        int x = 0;
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            var at = new Point(20 + x % 8 * 85, 20 + x / 8 * 80);
            var mark = new Mark { Tool = Tool.Shape, Shape = kind, Size = 3, Color = OverlayWindow.QuickColors[x % 8], Fill = x % 2 == 0 ? Colors.LightYellow : null, Points = [at, at + new Vector(65, 60)] };
            if (kind is ShapeKind.Curve or ShapeKind.Polygon) mark.Points.Add(at + new Vector(10, 55));
            paper.Doc.Add(mark);
            x++;
        }
        paper.Doc.MergeAll();
        var wave = Enumerable.Range(0, 60).Select(i => new Point(30 + i * 10, 300 + 25 * Math.Sin(i / 5.0))).ToList();
        foreach (var (tool, i) in new[] { Tool.Brush, Tool.Calligraphy, Tool.Highlighter }.Select((t, i) => (t, i)))
            paper.Doc.Add(new Mark { Tool = tool, Size = 12, Color = OverlayWindow.QuickColors[i + 3], Points = [.. wave.Select(p => p + new Vector(0, i * 50))] });
        ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().First(b => (Tool)b.Tag == Tool.Number).IsChecked = true;
        for (int i = 0; i < 4; i++) { paper.Press(new Point(780, 60 + i * 70)); paper.Release(); }
        paper.Doc.Add(new Mark { Tool = Tool.Text, Text = "Editable text", Color = Colors.Black, Font = new TextStyle("Segoe UI", 28), Points = [new Point(60, 540)] });
        paper.Doc.SetGuides([new Guide(true, 744), new Guide(false, 520)]);
        paper.Pick(paper.Doc.Layers.Count - 1);
        if (theme is not ("light" or "de"))
        {
            ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().First(b => (Tool)b.Tag == Tool.Move).IsChecked = true;
            paper.Pick([4, 5, 6, 7]);
            editor.Arrange("Group");
            // Stopped in the middle of a drag, so the smart guides show.
            if (theme == "fr") { paper.Pick(8); paper.Doc.Change(8, paper.Doc.Layers[8].Mark!.With(m => (m.Angle, m.Points) = (330, [new Point(300, 480)]))); }
            if (theme == "ru") { paper.Tool = Tool.Select; paper.Press(new Point(200, 100)); paper.MoveTo(new Point(420, 260)); paper.Release(); }
            if (theme == "ja") paper.Cancel();
            if (theme is "ja" or "fa") ((Panel)editor.FindName("Tools")).Children.OfType<RadioButton>().First(b => (Tool)b.Tag == Tool.Redact).IsChecked = true;
            if (theme == "dark") { paper.Pick(8); paper.Press(new Point(100, 560)); paper.MoveTo(new Point(100, 640)); paper.MoveTo(new Point(442, 497)); }
        }
        Shot((FrameworkElement)editor.Content, new Size(1280, 820), $"{folder}/editor-{theme}.png", (Brush)editor.FindResource("SolidBackgroundFillColorBaseBrush"));

        foreach (var (name, change) in new (string, Action<StartWindow>)[] { ("start", _ => { }), ("start-folded", bar => bar.Fold(true)), ("start-up", bar => bar.Turn(true)) })
        {
            var bar = new StartWindow();
            var view = (FrameworkElement)bar.Content;
            view.Measure(new Size(54, double.PositiveInfinity));
            LayOut(view, view.DesiredSize);
            change(bar);
            Shot(view, view.DesiredSize, $"{folder}/{name}-{theme}.png", Brushes.DimGray);
        }
        var words = PaintDocument.Blank(520, 200);
        foreach (var (cover, i) in Enum.GetValues<Cover>().Select((c, i) => (c, i)))
        {
            words.Add(new Mark { Tool = Tool.Text, Text = $"{cover}: anna.smith@example.com, 0171 5550 123", Color = Colors.Black, Font = new TextStyle("Segoe UI", 20), Points = [new Point(20, 20 + i * 60)] });
            words.Add(Mark.Redaction(cover, new Point(110, 18 + i * 60)).With(m => m.Points[1] = new Point(360, 50 + i * 60)));
        }
        Imaging.Save(words.Flatten(), $"{folder}/redact-{theme}.png");

        var overlay = new OverlayWindow(paper.Doc.Flatten(), new Int32Rect(0, 0, 1152, 648), [], SnipMode.Rectangle, canAdd: true);
        overlay.Select(new Rect(200, 60, 500, 420));
        if (theme != "light") overlay.SetTool(theme is "dark" or "ru" or "fa" ? Tool.Redact : Tool.Number);
        if (theme is "dark" or "ru" or "fa") { overlay.Press(new Point(230, 80)); overlay.MoveTo(new Point(520, 250)); overlay.Release(); }
        Shot((FrameworkElement)overlay.Content, new Size(1152, 648), $"{folder}/overlay-{theme}.png", Brushes.Black);

        var dialog = new ResizeDialog(1152, 648);
        Shot((FrameworkElement)dialog.Content, new Size(340, 380), $"{folder}/resize-{theme}.png", (Brush)dialog.FindResource("SolidBackgroundFillColorBaseBrush"));
        var keys = new ShortcutDialog(theme == "light" ? Shortcut.PrintScreen : Shortcut.Parse("Ctrl+Shift+S"), _ => false);
        if (theme != "light") Press((Button)keys.FindName("SaveButton"));
        Shot((FrameworkElement)keys.Content, new Size(380, 330), $"{folder}/shortcut-{theme}.png", (Brush)keys.FindResource("SolidBackgroundFillColorBaseBrush"));

        var message = LongestMessage();
        Shot((FrameworkElement)message.Content, new Size(520, 170), $"{folder}/message-{theme}.png", (Brush)message.FindResource("SolidBackgroundFillColorBaseBrush"));
        foreach (var (icon, name) in new[] { (MessageBoxImage.None, "save"), (MessageBoxImage.Error, "error"), (MessageBoxImage.Information, "info") })
        {
            var box = icon == MessageBoxImage.None ? new MessageDialog(Lang.T("Save this picture first?"), icon, Lang.T("Save"), Lang.T("Don't save"), Lang.T("Cancel")) : new MessageDialog(Lang.T(icon == MessageBoxImage.Error ? "Could not save the picture." : "No text found in this picture."), icon, Lang.T("OK"));
            Shot((FrameworkElement)box.Content, new Size(400, 130), $"{folder}/message-{name}-{theme}.png", (Brush)box.FindResource("SolidBackgroundFillColorBaseBrush"));
        }
        var colors = new ColorPicker(Colors.SeaGreen);
        Shot((FrameworkElement)colors.Content, new Size(340, 380), $"{folder}/colors-{theme}.png", (Brush)colors.FindResource("SolidBackgroundFillColorBaseBrush"));
        Shot(App.MakeTrayMenu(true), new Size(260, 430), $"{folder}/tray-{theme}.png", Brushes.SteelBlue);

        var settings = new SettingsWindow();
        Shot((FrameworkElement)settings.Content, new Size(settings.Width - 16, settings.Height - 39), $"{folder}/settings-{theme}.png", (Brush)settings.FindResource("SolidBackgroundFillColorBaseBrush"));

        settings = new SettingsWindow();
        settings.ShowRecording(new Int32Rect(0, 0, 3840, 2160));
        LayOut((FrameworkElement)settings.Content, new Size(settings.Width - 16, settings.Height - 39));
        Shot((FrameworkElement)settings.Content, new Size(settings.Width - 16, settings.Height - 39), $"{folder}/quality-{theme}.png", (Brush)settings.FindResource("SolidBackgroundFillColorBaseBrush"));

        foreach (var (index, label) in new[] { (3, "tiny"), (4, "lossless") })
        {
            var options = new SettingsWindow();
            options.ShowRecording(new Int32Rect(0, 0, 1458, 1456));
            options.Preset.SelectedIndex = index;
            Shot((FrameworkElement)options.Content, new Size(options.Width - 16, options.Height - 39), $"{folder}/{label}-{theme}.png", (Brush)options.FindResource("SolidBackgroundFillColorBaseBrush"));
        }
        var pin = new PinWindow(paper.Doc);
        LayOut((FrameworkElement)pin.Content, new Size(520, 310));
        // As if the pointer were on it.
        ((UIElement)((Panel)pin.Content).Children[1]).Opacity = 1;
        Shot((FrameworkElement)pin.Content, new Size(520, 310), $"{folder}/pin-{theme}.png", Brushes.SteelBlue);

        var cards = new CardWindow { Height = 720 };
        cards.Put(new PaintDocument(Noise(90, 60)));
        cards.Put(paper.Doc).Say(Lang.T("Copied the picture"), keep: true);
        // As if the pointer were on it.
        var near = cards.Put(paper.Doc);
        foreach (var part in new[] { ((Grid)near.Children[1]).Children[1], near.Children[3] }) part.Opacity = 1;
        cards.Put(paper.Doc);
        Shot((FrameworkElement)cards.Content, new Size(cards.Width, cards.Height), $"{folder}/cards-{theme}.png", Brushes.SteelBlue);
    }
}

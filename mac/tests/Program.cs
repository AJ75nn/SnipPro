using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SnipPro;
using static SnipPro.Lang;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;
using Vector = System.Windows.Vector;

// Self-check of the Mac app: dotnet run --project mac/tests [folder for pictures]. It runs on any system and opens no windows on the screen.
// With --live [folder] it tries what only a Mac can do, and covers the screen for a few seconds.
if (args is ["--live", var folder]) return Tests.Live(folder);
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false, OverlayPopups = true }).SetupWithoutStarting();
return Tests.Run(args.FirstOrDefault());

static partial class Tests
{
    public static int Run(string? shots)
    {
        if (shots != null) { Shoot(shots); return 0; }
        foreach (var (name, test) in new (string, Action)[]
        {
            ("settings", SettingsAndHistory),
            ("editor tools", EditorTools),
            ("boxes", Boxes), ("fill", Fill), ("filling", Filling), ("eraser", Eraser), ("marks", Marks), ("shapes", AllShapes), ("undo", UndoRedo), ("picture", WholePicture), ("turning", Turning),
            ("layers", Layers), ("collage", Collage), ("projects", Projects), ("redacted areas", Redacted), ("covered projects", CoveredProjects), ("files", MacFiles), ("toolbars", Toolbars), ("text direction", TextDirection), ("snipping", Snipping), ("windows", PickingWindows), ("typing", Typing), ("displays", Displays), ("editor", Editing), ("texts", Texts),
        })
            try { test(); }
            catch (Exception e) { failures++; Console.WriteLine($"FAILED: {name}: {e}"); }
        Console.WriteLine($"{checks} checks, {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    static void Settle() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }

    /// <summary>A made-up screen: 2 pixels per point, like most Macs.</summary>
    static BitmapSource Desktop(int width = 1440, int height = 900) => Imaging.Render(width * 2, height * 2, dc =>
    {
        void Box(double x, double y, double w, double h, byte r, byte g, byte b) => dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(r, g, b)), null, new Rect(x * 2, y * 2, w * 2, h * 2));
        Box(0, 0, width, height, 0x3A, 0x6E, 0xA5);
        Box(0, 0, width, 24, 0xE8, 0xE8, 0xEC);
        Box(200, 120, 700, 480, 0xFA, 0xFA, 0xFA);
        Box(200, 120, 700, 28, 0xD8, 0xD8, 0xDC);
        for (int i = 0; i < 12; i++) Box(230, 180 + i * 30, 560 - i % 4 * 60, 10, 0x90, 0x96, 0xA0);
    });

    static readonly Rect[] TwoWindows = [new(400, 240, 1400, 960), new(100, 100, 2600, 1600)];

    static Overlay Open(SnipMode mode = SnipMode.Rectangle, BitmapSource? screen = null)
    {
        screen ??= Desktop();
        var overlay = new Overlay(screen, new Size(screen.PixelWidth / 2, screen.PixelHeight / 2), TwoWindows, mode);
        overlay.SetRenderScaling(2);
        overlay.Show();
        Settle();
        return overlay;
    }

    static void Drag(Window w, Point a, Point b, RawInputModifiers keys = default)
    {
        w.MouseMove(a);
        w.MouseDown(a, MouseButton.Left, keys);
        w.MouseMove(a + (b - a) / 2, keys);
        w.MouseMove(b, keys);
        w.MouseUp(b, MouseButton.Left, keys);
        Settle();
    }
    static void Click(Window w, Point p) => Drag(w, p, p);
    static void Press(Window w, PhysicalKey key, RawInputModifiers keys = default)
    {
        // The key may close the window, which then can't be told that it was let go.
        try { w.KeyPressQwerty(key, keys); w.KeyReleaseQwerty(key, keys); } catch (ObjectDisposedException) when (!w.IsVisible) { }
        Settle();
    }
    static Button Named(Window w, string start) => w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) is string tip && tip.StartsWith(start) && b.IsEffectivelyVisible);
    static void Push(Window w, string button) { var b = Named(w, button); Click(w, (Point)b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value); }
    static Board BoardOf(Window w) => w.GetVisualDescendants().OfType<Board>().First();

    static BitmapSource Picture(Window w)
    {
        Settle();
        var frame = w.CaptureRenderedFrame()!;
        return Imaging.Normalize(new BitmapSource(frame.PixelSize.Width, frame.PixelSize.Height, () => frame));
    }

    // ---- Checks ------------------------------------------------------------------------------------------------

    static BitmapSource Stripes() => Imaging.Render(160, 100, dc => { for (int x = 0; x < 160; x += 4) dc.DrawRectangle(x % 8 == 0 ? Brushes.Black : Brushes.White, null, new Rect(x, 0, 4, 100)); });

    /// <summary>An area from 20, 20 to 120, 80.</summary>
    static Mark Redaction(Cover cover)
    {
        var area = Mark.Redaction(cover, new Point(20, 20));
        area.Points[1] = new Point(120, 80);
        return area;
    }

    /// <summary>Projects from Windows can hold redacted areas. Nothing of what they cover may show here either.</summary>
    static void Redacted()
    {
        foreach (var cover in new[] { Cover.Solid, Cover.Pixelate, Cover.Blur })
        {
            var pixels = Imaging.Pixels(new PaintDocument(Stripes(), [Redaction(cover)]).Flatten());
            var inside = Enumerable.Range(20, 60).SelectMany(y => pixels.Skip(y * 160 + 20).Take(100)).Select(p => p & 0xFF).ToList();
            Check(cover == Cover.Solid ? inside.All(v => v == 0) : inside.All(v => v is > 0 and < 255), $"nothing shows through a {cover} area");
        }
    }

    /// <summary>A project still holds what its redacted areas cover. Whoever saves one is asked about it, as on Windows.</summary>
    static void CoveredProjects()
    {
        string folder = Directory.CreateTempSubdirectory("SnipPro").FullName, path = folder + "/a.snippro", other = folder + "/b.snippro";
        // Whether the words or the stripes below the area can still be found in a project.
        (bool Words, bool Stripes) Hidden(string file)
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            using var json = new StreamReader(zip.GetEntry("picture.json")!.Open());
            var pixels = Imaging.Pixels(ProjectFile.Load(file).Layers[0].Image!);
            return (json.ReadToEnd().Contains("Password"), Enumerable.Range(24, 52).Any(y => pixels.Skip(y * 160 + 24).Take(92).Distinct().Count() > 1));
        }
        Mark Words(string text, double y) => new() { Tool = Tool.Text, Text = text, Color = Colors.Red, Font = new TextStyle("Arial", 12), Points = [new Point(30, y)] };
        try
        {
            foreach (var cover in new[] { Cover.Solid, Cover.Pixelate, Cover.Blur })
            {
                ProjectFile.Save(new PaintDocument(Stripes(), [Words("Password", 40), Redaction(cover)]), path);
                File.Delete(other);
                byte[] before = File.ReadAllBytes(path);
                var editor = new Editor(Editor.Read(path), path);
                editor.SetRenderScaling(2);
                editor.Show();
                Settle();
                var doc = editor.Board.Doc;
                void Save() => Press(editor, PhysicalKey.S, RawInputModifiers.Meta);
                void Answer(string button)
                {
                    editor.OwnedWindows[0].GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, button)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle();
                }
                doc.Add(Words("Note", 82));
                Save();
                Same(editor.OwnedWindows.Count, 1, $"saving a project with a {cover} area asks");
                if (editor.OwnedWindows.Count == 0) { editor.Board.Doc.MarkSaved(); editor.Close(); continue; }
                Same(string.Join("|", editor.OwnedWindows[0].GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).Select(b => b.Content)), "Make permanent|Keep editable|Cancel", "with the answers of the Windows app");
                Answer("Cancel");
                Save();
                editor.OwnedWindows[0].Close();
                Settle();
                Check(editor.Dirty && File.ReadAllBytes(path).SequenceEqual(before), "Cancel and closing the question save nothing");
                Save();
                Answer("Keep editable");
                Same((editor.Dirty, Hidden(path), ProjectFile.Load(path).Layers.Count), (false, (true, true), 4), "what is covered can be kept");
                doc.Add(Words("More", 2));
                Save();
                Same((editor.OwnedWindows.Count, editor.Dirty), (0, false), "and is not asked about again");

                var look = Imaging.Pixels(doc.Flatten());
                var saving = ImageActions.SaveTo(editor, doc, other);
                Settle();
                Check(!saving.IsCompleted && editor.OwnedWindows.Count == 1 && !File.Exists(other), "another file is asked about");
                Answer("Make permanent");
                Check(saving is { IsCompleted: true, Result: true }, "and saved after the answer");
                Same((Hidden(other), ProjectFile.Load(other).HidesContent), ((false, false), false), $"made permanent, nothing is left below a {cover} area");
                Check(Imaging.Pixels(ProjectFile.Load(other).Flatten()).Zip(look).All(p => Enumerable.Range(0, 4).All(c => Math.Abs((p.First >>> c * 8 & 255) - (p.Second >>> c * 8 & 255)) <= 2)), "and it looks the same");
                doc.Undo();
                Check(doc.HidesContent, "one step takes it back");
                saving = ImageActions.SaveTo(editor, doc, folder + "/flat.png");
                Settle();
                Check(saving is { IsCompleted: true, Result: true }, "a flat picture holds nothing, so nothing is asked");
                // The layer of the words goes, and the ones above it move down.
                editor.Board.Press(new Point(35, 88));
                editor.Board.Release();
                Same(editor.Board.Picked?.Text, "Note", "a text beside the area is picked");
                doc.KeepsHidden = null;
                Save();
                Answer("Make permanent");
                Same((editor.Dirty, Hidden(path)), (false, (false, false)), "the editor saves it for good too");
                Check(editor.Board.Picked?.Text is null or "Note", $"nothing else is picked then: {editor.Board.Picked?.Text}");
                Press(editor, PhysicalKey.Delete);
                Check(doc.Marks.Any(m => m.Text == "More"), "and Delete takes no other element");
                doc.MarkSaved();
                editor.Close();
                Settle();
            }
        }
        finally { Directory.Delete(folder, true); }
        foreach (string language in typeof(App).Assembly.GetManifestResourceNames().Where(n => n.EndsWith(".json")).Select(n => n.Split('.')[^2]).Prepend("en"))
        {
            Lang.Use(language);
            var owner = new Window();
            owner.Show();
            _ = Message.Ask(owner, T("This project still holds what lies under the redacted areas. Anyone who opens it can move them away."), T("Make permanent"), T("Keep editable"), T("Cancel"));
            Settle();
            var question = owner.OwnedWindows[0];
            Check(question.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).All(b => b.TranslatePoint(default, question) is { X: >= 19 and <= 401 } && b.TranslatePoint(new(b.Bounds.Width, 0), question) is { X: >= 19 and <= 401 }), $"the answers fit into the question in {language}");
            question.Close();
            owner.Close();
        }
        Lang.Use("en");
    }

    static void MacFiles()
    {
        string folder = Directory.CreateTempSubdirectory("SnipPro").FullName;
        try
        {
            var image = Imaging.Render(30, 20, Square(5, Color.FromArgb(128, 255, 0, 0)).Draw);
            Imaging.Save(image, folder + "/a.png");
            Check(Imaging.Pixels(Imaging.Load(folder + "/a.png")).Zip(Imaging.Pixels(image)).All(p => Enumerable.Range(0, 4).All(i => Math.Abs((p.First >>> i * 8 & 255) - (p.Second >>> i * 8 & 255)) <= 1)), "PNG keeps transparency");
            Imaging.Save(image, folder + "/a.jpg");
            var back = Imaging.Load(folder + "/a.jpg");
            Same((back.PixelWidth, back.PixelHeight), (30, 20), "JPEG size");
            Check((At(back, 28, 18) & 0xFF) > 250, "JPEG turns transparency white, not black");
            File.WriteAllText(folder + "/a.gif", "old");
            try { Imaging.Save(image, folder + "/a.gif"); Check(false, "GIF is not offered"); } catch (NotSupportedException) { Same(File.ReadAllText(folder + "/a.gif"), "old", "a kind that can't be written leaves the old file alone"); }
            File.WriteAllText(folder + "/b.png", "not a picture");
            try { Editor.Read(folder + "/b.png"); Check(false, "not a picture"); } catch (FormatException) { Check(true, "not a picture"); }
            // 65536 × 65536 is 0 when it is counted in 32 bits, and the pixels would land in memory that belongs to something else.
            foreach (int side in new[] { 65_536, 40_000, 16_001 })
            {
                File.WriteAllBytes(folder + "/c.png", PngOfSize(side));
                try { Editor.Read(folder + "/c.png"); Check(false, $"a picture that claims {side} × {side} is refused"); } catch (Exception e) when (e is InvalidDataException or FormatException) { Check(true, "refused"); }
            }
            foreach (var (w, h) in new[] { (65_536, 65_536), (65_536, 65_537), (int.MaxValue, 1), (0, 5), (-5, -5) })
                try { _ = new BitmapSource(w, h, () => throw new Exception("made")); Check(false, $"no bitmap of {w} × {h}"); } catch (FileFormatException) { Check(true, "refused"); }
        }
        finally { Directory.Delete(folder, true); }
    }

    static void Toolbars()
    {
        var monitor = new Rect(0, 0, 1440, 900);
        var (tools, actions) = (new Size(46, 390), new Size(190, 46));
        foreach (var sel in new[] { new Rect(200, 300, 600, 400), monitor, new Rect(1300, 800, 140, 100), new Rect(0, 0, 20, 20), new Rect(1430, 890, 10, 10), new Rect(0, 880, 1440, 20), new Rect(0, 0, 1440, 30), new Rect(500, 0, 300, 900) })
        {
            var (t, a) = Overlay.PlaceBars(sel, monitor, tools, actions, 8);
            Check(monitor.Contains(t) && monitor.Contains(a) && !t.IntersectsWith(a), $"bars stay on the display and apart for {sel}: {t} {a}");
        }
    }

    /// <summary>Text has to be drawn where its box is, in both directions.</summary>
    static void TextDirection()
    {
        foreach (var (text, wrap) in new (string, double?)[] { ("Hello there", null), ("سلام دنیا", null), ("Hello there you", 90), ("سلام دنیا خوبی", 90), ("Longlonglongword", 60) })
        {
            var mark = new Mark { Tool = Tool.Text, Text = text, Points = [new Point(200, 50)], Wrap = wrap, Color = Colors.Red };
            var p = Imaging.Pixels(Imaging.Render(500, 200, mark.Draw));
            var ink = p.Select((x, i) => (Ink: x != 0, X: i % 500, Y: i / 500)).Where(x => x.Ink).ToList();
            var box = mark.Bounds;
            Check(ink.Count > 50 && ink.Min(x => x.X) >= box.Left - 2 && ink.Max(x => x.X) <= box.Right + 2 && ink.Min(x => x.Y) >= box.Top - 2 && ink.Max(x => x.Y) <= box.Bottom + 2, $"\"{text}\" is drawn in its box {box}: {ink.Min(x => x.X)}–{ink.Max(x => x.X)}, {ink.Min(x => x.Y)}–{ink.Max(x => x.Y)}");
            if (wrap == null) Check(ink.Min(x => x.X) - box.Left < 6 && box.Right - ink.Max(x => x.X) < 6, $"\"{text}\" fills its box");
        }
    }

    static void Snipping()
    {
        var screen = Desktop();
        var overlay = Open(screen: screen);
        Same(At(Picture(overlay), 100, 1000) & 0xFF, (At(screen, 100, 1000) & 0xFF) / 2, "the screen is dimmed");
        Drag(overlay, new(250, 150), new(650, 450));
        // A pixel is half a point, and the last one counts.
        Same(At(Picture(overlay), 700, 500), At(screen, 700, 500), "the picked area is not");
        Push(overlay, "Arrow");
        Drag(overlay, new(300, 200), new(400, 260));
        var board = BoardOf(overlay);
        Same((board.Doc.Marks.Count(), board.Picked?.Points[1]), (1, (Point?)new Point(800, 520)), "an arrow is drawn in pixels of the picture");
        Drag(overlay, new(400, 260), new(420, 280));
        Same(board.Doc.Marks.Single().Points[1], new Point(840, 560), "and its end can be dragged at once");
        Push(overlay, "Numbered dots");
        Click(overlay, new(500, 200)); Click(overlay, new(550, 200));
        Same(string.Join(" ", board.Doc.Marks.Select(m => m.Describe())), "Arrow Dot 1 Dot 2", "dots count up");
        Press(overlay, PhysicalKey.Z, RawInputModifiers.Meta);
        Same(board.Doc.Marks.Count(), 2, "Command+Z takes one back");
        Press(overlay, PhysicalKey.Z, RawInputModifiers.Meta | RawInputModifiers.Shift);
        Same(board.Doc.Marks.Count(), 3, "Shift+Command+Z brings it back");
        Push(overlay, "Brush");
        Drag(overlay, new(300, 400), new(400, 420));
        Push(overlay, "Pick and move");
        Drag(overlay, new(350, 410), new(360, 420));
        Check(board.Doc.Marks.Last().Points[0] is { X: 620, Y: 820 }, $"strokes can be moved: {board.Doc.Marks.Last().Points[0]}");
        Press(overlay, PhysicalKey.Backspace);
        Same(board.Doc.Marks.Count(), 3, "and deleted");
        Click(overlay, new(900, 700));
        Same(board.Doc.Marks.Count(), 3, "a click beside the area does not throw drawings away");

        var picture = overlay.Compose();
        Same((picture.Width, picture.Height), (801, 601), "size of the snip");
        Same(string.Join(", ", picture.Layers.Select(l => l.Name)), "Background, Arrow, Dot 1, Dot 2", "every drawing is a layer of its own");
        Same(picture.Layers[1].Mark!.Points[0], new Point(100, 100), "at the right place");
        Check(Imaging.Pixels(picture.Layers[0].Image!).SequenceEqual(Imaging.Pixels(Imaging.Crop(screen, new Int32Rect(500, 300, 801, 601)))), "the snip is the screen, pixel for pixel");

        PaintDocument? edited = null;
        overlay.EditRequested += p => edited = p;
        Press(overlay, PhysicalKey.E, RawInputModifiers.Meta);
        Check(!overlay.IsVisible && edited?.Layers.Count == 4, "Command+E hands the drawings to the editor");

        overlay = Open(SnipMode.Freeform);
        foreach (var (i, p) in new Point[] { new(300, 200), new(500, 200), new(500, 400) }.Index()) if (i == 0) overlay.MouseDown(p, MouseButton.Left); else overlay.MouseMove(p);
        overlay.MouseUp(new(500, 400), MouseButton.Left);
        Settle();
        var free = overlay.Compose().Flatten();
        Same((At(free, 5, 390) >>> 24, At(free, 390, 20) >>> 24), (0, 255), "a freeform snip is see-through outside");
        Press(overlay, PhysicalKey.Escape);
        Check(!overlay.IsVisible, "Escape closes");
    }

    static void PickingWindows()
    {
        var overlay = Open(SnipMode.Window);
        Click(overlay, new(300, 300));
        Same((overlay.Compose().Width, overlay.Compose().Height), (1400, 960), "the front window");
        Press(overlay, PhysicalKey.Escape);
        overlay = Open(SnipMode.Window);
        Click(overlay, new(100, 400));
        Same((overlay.Compose().Width, overlay.Compose().Height), (2600, 1600), "the one behind it");
        overlay.Close();
        overlay = Open();
        Press(overlay, PhysicalKey.Digit3);
        Same((overlay.Compose().Width, overlay.Compose().Height), (2880, 1800), "3 takes the whole display");
        var window = overlay.GetVisualDescendants().OfType<Board>().First();
        Press(overlay, PhysicalKey.Enter);
        Check(!overlay.IsVisible, "Enter copies and closes");
        var other = Open();
        var pasted = ImageActions.Paste(other).GetAwaiter().GetResult();
        Same((pasted?.PixelWidth, pasted?.PixelHeight), ((int?)2880, (int?)1800), "the picture is on the clipboard");
        other.Close();
    }

    static void Typing()
    {
        var overlay = Open();
        Drag(overlay, new(250, 150), new(850, 550));
        var board = BoardOf(overlay);
        Push(overlay, "Text");
        Click(overlay, new(300, 200));
        Check(board.IsTyping, "a click starts a text");
        overlay.KeyTextInput("Hello v 1");
        Settle();
        Press(overlay, PhysicalKey.C, RawInputModifiers.Meta);
        Check(overlay.IsVisible, "while typing, Command+C belongs to the text");
        Click(overlay, new(700, 500));
        Same((board.IsTyping, board.Doc.Marks.SingleOrDefault()?.Text), (false, "Hello v 1"), "a click beside it ends the typing and starts no other text");
        Same(board.Doc.Marks.Single().Font.Size, 48.0, "text is as large as it looks on a sharp display");
        Click(overlay, new(310, 205));
        Check(board.IsTyping, "a click on a text opens it again");
        overlay.KeyTextInput("Bye");
        Press(overlay, PhysicalKey.Escape);
        Same((board.Doc.Marks.Single().Text, overlay.IsVisible), ("Hello v 1", true), "Escape drops the change, not the snip");
        Click(overlay, new(310, 205));
        overlay.KeyTextInput("Bye");
        Press(overlay, PhysicalKey.Enter, RawInputModifiers.Meta);
        Same(board.Doc.Marks.Single().Text, "Bye", "Command+Enter keeps it");
        var at = board.Doc.Marks.Single().Points[0];
        Drag(overlay, new(320, 215), new(360, 245));
        Same((board.IsTyping, board.Doc.Marks.Single().Points[0]), (false, at + new Vector(80, 60)), "the text tool drags a text, two pixels for each point");
        Drag(overlay, new(300, 400), new(420, 400));
        Click(overlay, new(700, 500));
        Same(board.Doc.Marks.Count(), 1, "a text box without text leaves nothing");
        overlay.MouseDown(new(360, 245), MouseButton.Left);
        Press(overlay, PhysicalKey.Escape);
        overlay.MouseUp(new(360, 245), MouseButton.Left);
        Settle();
        Same((board.IsTyping, overlay.IsVisible, board.Doc.Marks.Count()), (false, true, 1), "Escape while the mouse holds a text lets go of it");
        overlay.Close();
    }

    /// <summary>What happens on one display counts for the others.</summary>
    static void Displays()
    {
        var (a, b) = (Open(), Open());
        int started = 0;
        SnipMode? mode = null;
        a.Started += () => { started++; b.Clear(); };
        a.ModeChanged += m => { mode = m; b.SetMode(m, tell: false); };
        Drag(b, new(100, 100), new(300, 300));
        Drag(a, new(100, 100), new(300, 300));
        Same(started, 1, "picking an area is told once");
        Click(b, new(700, 500));
        Press(a, PhysicalKey.Escape);
        Press(b, PhysicalKey.Escape);
        var c = Open();
        c.ModeChanged += m => mode = m;
        Push(c, "Window");
        Same(mode, SnipMode.Window, "the button changes the mode");
        c.Close();
    }

    static void Editing()
    {
        var doc = new PaintDocument(Imaging.Crop(Desktop(), new Int32Rect(0, 0, 800, 600)), [Square(50, Colors.Red), Square(200, Colors.Blue), Square(300, Colors.Red)]);
        doc.Select([1, 2]); doc.Group(); doc.SetVisible(3, false); doc.SetOpacity(.5); doc.SetGuides([new Guide(true, 40)]);
        string path = Path.Combine(Path.GetTempPath(), $"SnipPro check {Guid.NewGuid():N}.snippro");
        try
        {
            ProjectFile.Save(doc, path);
            var editor = new Editor(Editor.Read(path), path);
            editor.SetRenderScaling(2);
            editor.Show();
            Settle();
            var board = editor.Board;
            Push(editor, "Collapse");
            Check(!editor.GetVisualDescendants().OfType<SnipPro.ToolBar>().Single().IsVisible, "fold the editor");
            Push(editor, "Show all the tools for drawing and editing");
            Check(editor.GetVisualDescendants().OfType<SnipPro.ToolBar>().Single().IsVisible, "restore the editor");
            board.SetTool(Tool.Brush);
            Same(board.PreviewDiameter, Board.Thickness * 2, "Retina brush diameter");
            board.SetTool(Tool.Highlighter);
            Same(board.PreviewDiameter, (Board.Thickness * 4 + 6) * 2, "Retina highlighter diameter");
            board.SetTool(null);
            Same((Math.Round(board.Px, 2), editor.Title), (2, $"{Path.GetFileNameWithoutExtension(path)} – SnipPro"), "a small picture is shown in its real size");
            Point On(double x, double y) => (Point)board.TranslatePoint(new(x, y), editor)!.Value;
            // The square has no outline to grab, but it is filled.
            Drag(editor, On(55, 55), On(155, 75));
            Same(board.Doc.Layers[1].Mark!.Bounds.TopLeft, new Point(150, 70), "an element can be moved");
            Check(editor.Title!.StartsWith("• "), "the title shows that it is not saved");
            Press(editor, PhysicalKey.S, RawInputModifiers.Meta);
            Check(!editor.Dirty, "Command+S saves a project without asking");
            var back = ProjectFile.Load(path);
            Same(string.Join("|", back.Layers.Select(l => $"{l.Name},{l.Group},{l.Visible},{l.Opacity}")), string.Join("|", doc.Layers.Select(l => $"{l.Name},{l.Group},{l.Visible},{l.Opacity}")), "groups, hidden layers and opacity are kept");
            Same((back.Guides.Count, back.Layers[1].Mark!.Bounds.TopLeft), (1, new Point(150, 70)), "guides too, with the change");
            Press(editor, PhysicalKey.Delete);
            Same(board.Doc.Layers.Count, 3, "the picked element is deleted");
            Press(editor, PhysicalKey.Z, RawInputModifiers.Meta);
            Same((board.Doc.Layers.Count, editor.Dirty), (4, false), "and brought back");
            Push(editor, "Rectangle");
            Drag(editor, On(400, 300), On(500, 400));
            editor.Close();
            Settle();
            Check(editor.IsVisible && editor.OwnedWindows.Count == 1, "closing asks about unsaved work");
            var question = editor.OwnedWindows[0];
            var buttons = question.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).ToList();
            Same(string.Join(" ", buttons.Select(b => b.Content)), "Save Don't save Cancel", "with three answers");
            buttons[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle();
            Check(editor.IsVisible, "Cancel keeps it open");
            editor.Close();
            Settle();
            editor.OwnedWindows[0].GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Don't save")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle();
            Check(!editor.IsVisible, "Don't save closes it");
        }
        finally { File.Delete(path); }
    }

    /// <summary>Every text the Mac app shows has to be in the files of all languages.</summary>
    static void Texts()
    {
        var keys = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(typeof(App).Assembly.GetManifestResourceStream("SnipPro.Languages.de.json")!)!;
        string source = Path.Combine(Path.GetDirectoryName(Here())!, "..");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs"))
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"(?<![\w.])(?:T|Tip|Dated|Snip)\((?:hotkey \? \$""\{T\()?""(?<text>[^""]+)"""))
                Check(keys.ContainsKey(match.Groups["text"].Value), $"{Path.GetFileName(file)}: \"{match.Groups["text"].Value}\" is not translated");
        foreach (var name in new[] { "Rectangle", "Window", "Full screen", "Freeform", "Red", "Orange", "Yellow", "Green", "Light blue", "Blue", "Purple", "Pink", "Black", "Gray", "White", "Brown" }) Check(keys.ContainsKey(name), name);
        Same((Keys("Ctrl+Shift+Z"), Keys("Ctrl+C"), Keys("Enter")), ("⇧⌘Z", "⌘C", "↩"), "shortcuts as a Mac writes them");
    }

    static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    // ---- Pictures to look at -----------------------------------------------------------------------------------

    static void EditorTools()
    {
        var doc = new PaintDocument(Desktop(80,60));
        var board = new Board(doc) { EditorMode = true };
        var start = Board.Color;
        var thickness = Board.Thickness;
        void Stroke(object tool)
        {
            board.SetTool(tool);
            board.Press(new(10,10));
            board.MoveTo(new(60,40));
            board.MoveTo(new(40,80));
            board.Release();
        }
        foreach (var shape in Enum.GetValues<ShapeKind>())
        {
            Stroke(shape);
            Check(doc.Marks.Single().Shape == shape && Imaging.Pixels(doc.Flatten()).Length == 160*120, $"draw {shape}");
            board.Undo();
        }
        foreach (var tool in new[] { Tool.Pencil, Tool.Calligraphy, Tool.Airbrush, Tool.Brush, Tool.Highlighter })
        {
            Stroke(tool);
            Same(doc.Marks.Single().Tool,tool,$"draw {tool}");
            board.Undo();
        }
        foreach (var cover in Enum.GetValues<Cover>())
        {
            Stroke(cover);
            Check(doc.Marks.Single().IsCover && doc.HidesContent && doc.Flatten().PixelWidth == 160,$"cover {cover}");
            board.Undo();
        }
        Stroke(Tool.Select);
        Same((board.CopyPixels().PixelWidth,board.CopyPixels().PixelHeight),(31,71),"selection includes both endpoints");
        board.Crop(false);
        Same((doc.Width,doc.Height),(31,71),"crop the image");
        board.Undo();
        Stroke(Tool.Lasso);
        Check(board.Selection != null && Imaging.Pixels(board.CopyPixels())[49] == 0, "lasso clips copied pixels");
        board.SetTool(Tool.Picker);
        board.Press(new(8,90));
        Same(Board.Color,Color.FromRgb(0x3A,0x6E,0xA5),"sample picture color");
        var overlay = Open(SnipMode.Rectangle,Desktop(180,140));
        overlay.PickColor(board);
        overlay.Press(new(10,12));
        Same(Board.Color,Color.FromRgb(0xE8,0xE8,0xEC),"sample frozen desktop color");
        board.SetSecondary(Colors.Blue);
        board.StyleShape(true,false);
        Stroke(ShapeKind.Ellipse);
        Check(doc.Marks.Single().Fill == Colors.Blue && !doc.Marks.Single().Outline,"secondary shape color");
        board.Undo();
        board.SetSecondary(Colors.White);
        board.SetPen(Colors.Red,10);
        board.SetTool(Tool.Fill);
        board.Press(new(8,90));
        Same(Imaging.Pixels(doc.Flatten())[90*160+8],Imaging.Premultiplied(Colors.Red),"flood fill");
        board.Undo();
        var before = Imaging.Pixels(doc.Flatten());
        var scratch = new WriteableBitmap(doc.Flatten());
        _ = scratch.Native;
        Imaging.Erase(scratch,new(12,12),new(15,15),8,0);
        var shown = Imaging.Render(160,120,dc => dc.DrawImage(scratch,new Rect(0,0,160,120)));
        Same(Imaging.Pixels(shown)[12*160+12],0,"eraser updates a rendered bitmap");
        Stroke(Tool.Eraser);
        Check(!Imaging.Pixels(doc.Flatten()).SequenceEqual(before),"erase an image");
        board.Undo();
        Check(Imaging.Pixels(doc.Flatten()).SequenceEqual(before),"undo restores erased pixels");
        board.TransformPicture(d => d.Turn(Turn.Right));
        Same((doc.Width,doc.Height),(120,160),"turn image");
        board.Undo();
        Stroke(ShapeKind.Rectangle);
        board.Align(Side.Left);
        Same(doc.Active.Mark!.Bounds.Left,0d,"align an element to the image edge");
        board.Place(20,30);
        Same(doc.Active.Mark!.Bounds.TopLeft,new Point(20,30),"place a layer numerically");
        doc.DuplicateLayer(); doc.DuplicateLayer();
        doc.Select([1,2,3]);
        board.Align(Side.Top);
        Same(doc.Marks.Select(m => m.Bounds.Top).Distinct().Count(),1,"align selected layers");
        board.Distribute(false);
        var positions = doc.Marks.Select(m => m.Bounds.Left).Order().ToArray();
        Same(positions[2]-positions[1],positions[1]-positions[0],"distribute three layers");
        board.SetTool(null);
        board.SetPen(start,thickness);
    }

    static void SettingsAndHistory()
    {
        var original = Preferences.Folder;
        var old = Preferences.Current;
        string dir = Path.Combine(Path.GetTempPath(), $"SnipPro-{Guid.NewGuid():N}");
        Preferences.Folder = dir;
        try
        {
            var p = new Preferences { Language = "fa", Key = "M", Cards = true, History = true, Copies = dir, Delay = 5, Aids = Aids.All };
            p.Save();
            Same(Preferences.Load(), p, "all preferences survive a relaunch");
            Same(Mac.Keys.IndexOf('M'),46,"M hardware key");
            Same(Mac.Keys.IndexOf('2'),19,"default hardware key");
            var doc = new PaintDocument(Desktop(160,100));
            var board = new Board(doc) { EditorMode = true };
            board.Press(new(5,40)); board.MoveTo(new(70,40)); board.Release();
            Same(doc.Guides.Single(),new Guide(true,70),"drag a guide from a ruler");
            History.Keep(doc, true);
            Same(ProjectFile.Load(History.Files.Single().FullName).Guides.Single(),doc.Guides.Single(),"editable history");
            Same(Directory.GetFiles(dir,"*.png").Length,1,"save copied picture");
            History.Clean(true);
            Check(!History.Files.Any() && Directory.GetFiles(dir,"*.png").Length == 1,"clearing history preserves copies");
            Preferences? saved = null;
            var settings = new Settings(value => saved = value);
            settings.Show(); Settle();
            for (int i = 0; i < Settings.Sections.Length; i++)
            {
                settings.ShowPage(i); Settle();
                Check(settings.Pages[i].IsEffectivelyVisible && settings.Pages[i].Bounds.Width > 0, Settings.Sections[i]);
            }
            settings.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,"Save")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Same(saved,p,"save without changes preserves preferences");
            var video = new Settings(value => saved = value,4);
            video.Show(); Settle();
            var choices = video.Pages[4].GetVisualDescendants().OfType<ComboBox>().ToArray();
            Same(choices.Length,9,"recording quality and encoder fields");
            choices[0].SelectedIndex = 3; Settle();
            video.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content,"Save")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Same(saved!.Video,RecordingProfile.Tiny,"Windows tiny recording preset");
            Check(!saved.Webcam && !saved.Microphone && !saved.SystemAudio,"profiles do not enable capture devices");
            var cancel = new Settings(_ => Check(false,"cancel must not apply settings"));
            cancel.Show(); Settle(); Press(cancel, PhysicalKey.Escape);
            Check(!cancel.IsVisible,"escape cancels settings");
            var launcher = new Launcher(() => {}, () => {}, _ => {});
            launcher.Show(); Settle();
            Push(launcher,"Collapse");
            Check(!launcher.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && Equals(ToolTip.GetTip(b),"Take a picture")), "fold launcher");
            launcher.Close();
            var o = Open(SnipMode.Screen, Desktop(160,100));
            o.SelectAll();
            o.PointerAt = new(40,40);
            Check(o.Compose().Marks.Single().IsPicture,"editable pointer");
            o.Close();
            var editor = new Editor(doc);
            editor.Show(); Settle();
            Push(editor, "Layers");
            Check(editor.GetVisualDescendants().OfType<LayerList>().Single().IsEffectivelyVisible, "open layer panel");
            int count = doc.Layers.Count;
            Push(editor,"New layer");
            Same(doc.Layers.Count, count + 1, "add a layer from the panel");
            Push(editor,"Delete layer");
            Same(doc.Layers.Count, count, "remove a layer from the panel");
            doc.MarkSaved();
            editor.Close();
        }
        finally
        {
            Preferences.Current = old;
            Preferences.Folder = original;
            if (Directory.Exists(dir)) Directory.Delete(dir,true);
        }
    }

    static void Shoot(string folder)
    {
        Directory.CreateDirectory(folder);
        void Save(Window w, string name) => Imaging.Save(Picture(w), Path.Combine(folder, name + ".png"));
        foreach (var language in new[] { "en", "de", "fa" })
        {
            Lang.Use(language);
            var overlay = Open(SnipMode.Window);
            var settings = new Settings(_ => {});
            settings.Show(); Settle();
            settings.ShowPage(2); Settle();
            Save(settings, $"{language} settings");
            settings.ShowPage(4); Settle();
            Save(settings, $"{language} video");
            settings.Close();
            var launcher = new Launcher(() => {}, () => {}, _ => {});
            launcher.Show(); Settle(); Save(launcher, $"{language} launcher"); launcher.Close();
            overlay.MouseMove(new Avalonia.Point(300, 300));
            Save(overlay, $"{language} picking");
            overlay.SetMode(SnipMode.Rectangle);
            Drag(overlay, new(250, 150), new(850, 560));
            var board = BoardOf(overlay);
            board.SetTool(ShapeKind.Arrow); Drag(overlay, new(300, 200), new(420, 280));
            board.SetTool(ShapeKind.Rectangle); Drag(overlay, new(450, 200), new(600, 260));
            board.SetTool(Tool.Highlighter); Drag(overlay, new(300, 330), new(560, 330));
            board.SetTool(Tool.Text); Click(overlay, new(300, 380)); overlay.KeyTextInput(language == "fa" ? "سلام دنیا" : "Look here"); Settle();
            Save(overlay, $"{language} typing");
            board.CommitText();
            Save(overlay, $"{language} typed");
            board.SetTool(Tool.Number); Click(overlay, new(650, 420)); Click(overlay, new(700, 420));
            var copy = overlay.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) is string tip && tip.Contains("⌘C"));
            ToolTip.SetIsOpen(copy, true);
            Save(overlay, $"{language} drawing");
            var picture = overlay.Compose();
            overlay.Close();
            foreach (var theme in language == "en" ? new[] { "light", "dark" } : ["light"])
            {
                Application.Current!.RequestedThemeVariant = theme == "dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
                var editor = new Editor(picture);
                editor.SetRenderScaling(2);
                editor.Show();
                Save(editor, $"{language} editor {theme}");
                if (language == "en")
                {
                    Push(editor, "Layers");
                    editor.SetRenderScaling(1); Settle();
                    Save(editor, $"{language} layers {theme}");
                }
                _ = Message.Ask(null, T("macOS does not let SnipPro see the screen yet. Switch SnipPro on in System Settings under screen recording, then start it again."), T("Open System Settings"), T("Cancel"));
            }
        }
        Lang.Use("en");
    }
}

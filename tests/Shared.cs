using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipPro;

/// <summary>Checks of the files that the Windows and the Mac app share. Both run them.</summary>
static partial class Tests
{
    static int failures, checks;

    static void Check(bool ok, string what)
    {
        checks++;
        if (ok) return;
        failures++;
        Console.WriteLine("FAILED: " + what);
    }

    static void Same<T>(T actual, T expected, string what) => Check(Equals(actual, expected), $"{what}: expected {expected}, got {actual}");

    static int At(BitmapSource image, int x, int y) => Imaging.Pixels(image)[y * image.PixelWidth + x];

    const int White = -1, Red = unchecked((int)0xFFFF0000), Blue = unchecked((int)0xFF0000FF);

    static void Boxes()
    {
        var r = new Rect(10, 10, 100, 50);
        Same(Box.Resize(r, 4, new Vector(5, 6)), new Rect(10, 10, 105, 56), "drag corner");
        Same(Box.Resize(r, 7, new Vector(120, 99)), new Rect(110, 10, 20, 50), "dragging past the other side flips the box");
        Same(Box.Resize(r, 4, new Vector(100, 0), keepRatio: true), new Rect(10, 10, 200, 100), "keep ratio");
        Same(Box.MoveInside(r, new Vector(-50, 999), new Rect(0, 0, 200, 200)), new Rect(0, 150, 100, 50), "move is clamped");
        Same(Box.ToPixels(new Rect(-5, 3.4, 20, 500), 100, 100), new Int32Rect(0, 3, 15, 97), "clip to picture");
        Check(Box.ToPixels(new Rect(200, 0, 5, 5), 100, 100).IsEmpty, "box outside the picture is empty");
        Same(Box.HandleAt(r, new Point(108, 58), 7), 4, "corner handle found");
        Same(Box.HandleAt(r, new Point(40, 30), 7), -1, "no handle inside");
    }

    static void Fill()
    {
        // A box outline with a one-pixel wall: the area must stay inside, including behind an inner wall.
        const int n = 40;
        var p = new int[n * n];
        Array.Fill(p, White);
        for (int i = 5; i < 35; i++) p[5 * n + i] = p[34 * n + i] = p[i * n + 5] = p[i * n + 34] = Blue;
        for (int i = 5; i < 30; i++) p[i * n + 20] = Blue;
        var inside = Imaging.Region(p, n, 10, 10);
        Same(inside.Count(x => x), 28 * 28 - 24, "the area covers the inside and goes round the inner wall");
        Check(!Imaging.TouchesEdge(inside, n), "it is closed in");
        Check(Imaging.TouchesEdge(Imaging.Region(p, n, 0, 0), n), "the outside is not");
        Check(Imaging.Trim(Imaging.FromPixels(new int[n * n], n, n)) == null, "nothing to trim from an empty picture");
    }

    /// <summary>Filling must respect outlines although they are separate layers.</summary>
    static void Filling()
    {
        Mark Frame(double a, double b) => new() { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Size = 2, Color = Colors.Red, Points = [new Point(a, a), new Point(b, b)] };
        var doc = PaintDocument.Blank(60, 60);
        doc.Add(Frame(10, 40));
        doc.Fill(new Point(25.5, 25.5), Colors.Blue, 0);
        Same((doc.Layers.Count, doc.Active.Mark!.Fill), (2, (Color?)Colors.Blue), "filling inside a shape fills the shape itself");
        Same((At(doc.Flatten(), 25, 25), At(doc.Flatten(), 50, 50)), (Blue, White), "and nothing else");
        doc.Fill(new Point(25.5, 25.5), Colors.Red, 0);
        Same(doc.Layers[1].Mark!.Fill, (Color?)Colors.Red, "filling again changes the colour");
        doc.Fill(new Point(50.5, 50.5), Colors.Blue, 0);
        Same((doc.Layers.Count, doc.ActiveIndex), (3, 1), "filling the background adds a layer right above it, below the shape");
        doc.Change(2, doc.Layers[2].Mark!.Moved(new Vector(15, 15)));
        Same(At(doc.Flatten(), 12, 12), Blue, "without a hole where the shape was");

        // Four separate lines closing in an area.
        doc = PaintDocument.Blank(60, 60);
        foreach (var (a, b) in new[] { ((10, 10), (40, 10)), ((40, 10), (40, 40)), ((40, 40), (10, 40)), ((10, 40), (10, 10)) })
            doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Line, Size = 3, Points = [new Point(a.Item1, a.Item2), new Point(b.Item1, b.Item2)] });
        doc.Fill(new Point(25.5, 25.5), Colors.Blue, 0);
        Same((At(doc.Flatten(), 25, 25), At(doc.Flatten(), 50, 50)), (Blue, White), "an area closed in by single lines fills too");
    }

    static void Eraser()
    {
        var bmp = new WriteableBitmap(Imaging.FromPixels([.. Enumerable.Repeat(White, 900)], 30, 30));
        Imaging.Erase(bmp, new Point(5, 15), new Point(25, 15), 10, 0);
        var p = Imaging.Pixels(bmp);
        Same(p[15 * 30 + 15], 0, "middle of the eraser is clear");
        Same(p[2 * 30 + 15], White, "outside the eraser is kept");
        Check(p.All(x => (x & 255) == (x >>> 24)), "soft edge keeps white white");
        bmp = new WriteableBitmap(Imaging.FromPixels([.. Enumerable.Repeat(White, 900)], 30, 30));
        Imaging.Erase(bmp, new Point(5, 15), new Point(25, 15), 9.5, White);
        Check(Imaging.Pixels(bmp).All(x => x == White), "erasing white to white changes nothing, even on the soft edge");
    }

    static void Marks()
    {
        BitmapSource Draw(Mark m) => Imaging.Render(40, 40, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 40, 40)); m.Draw(dc); });
        var dot = Draw(new Mark { Tool = Tool.Pencil, Size = 1, Points = [new Point(7.5, 9.5)] });
        Same(Imaging.Pixels(dot).Count(x => x != White), 1, "a pencil click paints one pixel");
        Same(At(dot, 7, 9), Red, "and it is the clicked one");
        foreach (int size in new[] { 1, 2, 3, 6 })
        {
            var box = Imaging.Pixels(Draw(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Size = size, Points = [new Point(4, 4), new Point(30, 24)] }));
            Same(box.Count(x => x == Red), 26 * 20 - (26 - 2 * size) * (20 - 2 * size), $"{size} px rectangle outline is sharp");
            Same(box.Count(x => x != Red && x != White), 0, $"{size} px rectangle has no blurred pixels");
        }
        var stroke = Draw(new Mark { Tool = Tool.Highlighter, Size = 8, Points = [new Point(5, 20), new Point(35, 20), new Point(5, 20), new Point(35, 20)] });
        Same(At(stroke, 20, 20), At(stroke, 12, 20), "a highlighter crossing itself stays even");
        Check(At(stroke, 20, 20) is var h && h != Red && h != White, "highlighter is see-through");
        var filled = Draw(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Size = 6, Opacity = .5, Color = Colors.Red, Fill = Colors.Red, Points = [new Point(4, 4), new Point(34, 34)] });
        Same(At(filled, 6, 20), At(filled, 20, 20), "outline and fill do not double up when transparent");
        var line = new Mark { Tool = Tool.Shape, Shape = ShapeKind.Line, Points = [new Point(5, 9), new Point(25, 9)] };
        Same(line.DragHandle(1, new Vector(3, 20), false).Points[1], new Point(28, 29), "a line is edited by its ends");
        Same(line.Points[1], new Point(25, 9), "editing a copy leaves the original alone");
        Same(Mark.Constrain(new Point(0, 0), new Point(10, -4), ShapeKind.Rectangle), new Point(10, -10), "Shift makes squares");
    }

    static void AllShapes()
    {
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            var mark = new Mark { Tool = Tool.Shape, Shape = kind, Size = 2, Fill = Colors.Blue, Points = [new Point(5, 5), new Point(55, 45)] };
            if (kind is ShapeKind.Polygon or ShapeKind.Curve) mark.Points.Add(new Point(10, 40));
            var p = Imaging.Pixels(Imaging.Render(60, 50, mark.Draw));
            Check(p.Count(x => x != 0) > 40, $"{kind} draws something");
            // Lines have round caps that reach just over the corner points. A curve bends through its points and may swing wider.
            Check(kind == ShapeKind.Curve || !p.Where((x, i) => x != 0 && (i % 60 is < 3 or > 57 || i / 60 is < 3 or > 47)).Any(), $"{kind} stays in its box");
            Check(!Shapes.Icon(kind).Bounds.IsEmpty, $"{kind} has an icon");
        }
    }

    static Mark Square(double at, Color color) => new Mark() { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Outline = false, Fill = color, Points = [new Point(at, at), new Point(at + 10, at + 10)] };

    static void UndoRedo()
    {
        var doc = PaintDocument.Blank(50, 50);
        Check(!doc.Dirty && !doc.CanUndo, "a new picture is clean");
        doc.Add(Square(5, Colors.Red));
        Same(At(doc.Flatten(), 8, 8), Red, "drawn");
        Check(doc.Dirty, "drawing makes it unsaved");
        doc.Undo();
        Same(At(doc.Flatten(), 8, 8), White, "undone");
        Check(!doc.Dirty, "back at the saved state it is clean again");
        doc.Redo();
        Same(At(doc.Flatten(), 8, 8), Red, "redone");
        doc.Change(1, doc.Active.Mark!.Moved(new Vector(20, 20)));
        doc.Change(1, doc.Active.Mark!.With(m => m.Fill = Colors.Blue));
        Same((At(doc.Flatten(), 28, 28), At(doc.Flatten(), 8, 8)), (Blue, White), "moved and recoloured");
        doc.Undo();
        Same(At(doc.Flatten(), 28, 28), Red, "undo takes back the colour");
        doc.Undo();
        Same((At(doc.Flatten(), 8, 8), At(doc.Flatten(), 28, 28)), (Red, White), "undo takes back the move");
        doc.MarkSaved();
        var gesture = new object();
        doc.Clear(0, new RectangleGeometry(new Rect(5, 5, 10, 10)), Colors.White, gesture);
        doc.Add(Square(30, Colors.Blue), gesture: gesture);
        doc.Undo();
        Check(!doc.Dirty, "cutting and dropping a piece is one undo step");
        doc.Add(Square(1, Colors.Blue));
        Check(!doc.CanRedo, "a new change drops the redo steps");
    }

    static void WholePicture()
    {
        PaintDocument Make()
        {
            var pixels = Enumerable.Repeat(White, 40 * 20).ToArray();
            pixels[2 * 40 + 3] = Red;
            return new PaintDocument(Imaging.FromPixels(pixels, 40, 20), [new Mark { Tool = Tool.Pencil, Size = 1, Color = Colors.Blue, Points = [new Point(5.5, 2.5)] }]);
        }
        void Expect(string what, Action<PaintDocument> change, int width, int height, (int X, int Y) red, (int X, int Y) blue)
        {
            var doc = Make();
            change(doc);
            Same((doc.Width, doc.Height, At(doc.Flatten(), red.X, red.Y), At(doc.Flatten(), blue.X, blue.Y)), (width, height, Red, Blue), what);
            Check(doc.Layers[1].Mark != null, what + ": the element is still an element");
        }
        Expect("rotated right", d => d.Turn(Turn.Right), 20, 40, (17, 3), (17, 5));
        Expect("rotated left", d => d.Turn(Turn.Left), 20, 40, (2, 36), (2, 34));
        Expect("flipped sideways", d => d.Turn(Turn.FlipHorizontal), 40, 20, (36, 2), (34, 2));
        Expect("flipped upside down", d => d.Turn(Turn.FlipVertical), 40, 20, (3, 17), (5, 17));
        Expect("cropped", d => d.Crop(new Int32Rect(2, 1, 10, 8)), 10, 8, (1, 1), (3, 1));
        Expect("paper grown", d => d.ResizeCanvas(60, 30, Colors.Blue), 60, 30, (3, 2), (45, 25));
        var doc = Make();
        doc.Scale(80, 40);
        Same((doc.Width, doc.Height, At(doc.Flatten(), 11, 5)), (80, 40, Blue), "stretched");
    }

    /// <summary>Turned elements must look exactly like their turned pixels.</summary>
    static void Turning()
    {
        var picture = Mark.Picture(Noise(17, 9), new Point(12, 20));
        var arrow = new Mark { Tool = Tool.Shape, Shape = ShapeKind.ArrowRight, Size = 2, Fill = Colors.Blue, Points = [new Point(8, 10), new Point(48, 34)] };
        foreach (var (name, mark, tolerance) in new[] { ("picture", picture, 0), ("block arrow", arrow, 40) })
            foreach (var turns in new Turn[][] { [Turn.Right], [Turn.Left], [Turn.FlipHorizontal], [Turn.FlipVertical], [Turn.Right, Turn.FlipHorizontal], [Turn.FlipVertical, Turn.Left, Turn.Left] })
            {
                var (element, pixels) = (new PaintDocument(Imaging.Render(60, 44, _ => { }), [mark]), new PaintDocument(Imaging.Render(60, 44, mark.Draw)));
                foreach (var t in turns) { element.Turn(t); pixels.Turn(t); }
                var (a, b) = (Imaging.Pixels(element.Flatten()), Imaging.Pixels(pixels.Flatten()));
                int worst = a.Zip(b).Max(p => Enumerable.Range(0, 4).Max(i => Math.Abs((p.First >>> i * 8 & 255) - (p.Second >>> i * 8 & 255))));
                Check(worst <= tolerance, $"{name} turned {string.Join(" + ", turns)} differs by {worst}");
            }
        var text = new Mark { Tool = Tool.Text, Text = "Hello", Points = [new Point(10, 10)] };
        var turned = text.Turned(Turn.Right);
        Same((Math.Round(turned.Bounds.Width, 3), Math.Round(turned.Bounds.Height, 3)), (Math.Round(text.Bounds.Height, 3), Math.Round(text.Bounds.Width, 3)), "turned text swaps its sides");
        Check(turned.IsText && turned.Text == "Hello", "and stays text");
        var back = turned.Turned(Turn.Left);
        Check((back.Bounds.TopLeft - text.Bounds.TopLeft).Length < 2 && back.Turns == 0, "turning back restores it");
    }

    static void Layers()
    {
        var doc = PaintDocument.Blank(50, 50);
        doc.Add(Square(5, Colors.Red));
        Same(At(doc.Layers[0].Image!, 8, 8), White, "the layer below is untouched");
        doc.SetOpacity(.8); doc.SetOpacity(.7); doc.SetOpacity(.5);
        Check((At(doc.Flatten(), 12, 12) & 0xFF) is 0x7E or 0x7F, "layer opacity");
        doc.Undo();
        Same(doc.Active.Opacity, 1.0, "one opacity drag is one undo step");
        doc.MoveLayer(-1);
        Same(At(doc.Flatten(), 12, 12), White, "moved under the white background");
        doc.MoveLayer(1);
        doc.SetVisible(1, false);
        Same(At(doc.Flatten(), 12, 12), White, "hidden");
        doc.SetVisible(1, true);
        doc.DuplicateLayer();
        Same((doc.Layers.Count, At(doc.Flatten(), 25, 25), At(doc.Flatten(), 8, 8)), (3, Red, Red), "a duplicated element is shifted");
        doc.MergeDown();
        Same((doc.Layers.Count, doc.Active.Mark!.Bounds), (2, new Rect(5, 5, 26, 26)), "two elements merge into one piece");
        doc.Clear(1, new RectangleGeometry(new Rect(5, 5, 5, 5)), Colors.Blue);
        Same((At(doc.Flatten(), 7, 7), At(doc.Flatten(), 12, 12)), (White, Red), "cut parts of an element are see-through");
        doc.MergeDown();
        Same((doc.Layers.Count, doc.Active.Mark, doc.Active.Paper), (1, null, true), "merging onto the background makes it part of it");
        doc.AddLayer();
        doc.MergeAll();
        doc.DeleteLayer();
        Same(doc.Layers.Count, 1, "the last layer can't be deleted");
        doc.AddLayer(); doc.MarkSaved();
        doc.ActiveIndex = 0;
        Check(!doc.Dirty, "picking a layer is not a change");
    }

    static void Collage()
    {
        var sizes = new Size[] { new(800, 600), new(300, 900), new(1200, 200), new(400, 400), new(640, 480) };
        var (places, total) = PaintDocument.Pack(sizes, 16);
        var boxes = places.Zip(sizes, (p, s) => new Rect(p, s)).ToList();
        for (int i = 0; i < boxes.Count; i++)
        {
            Check(new Rect(total).Contains(boxes[i]), "collage piece inside the paper");
            for (int j = 0; j < i; j++) Check(!boxes[i].IntersectsWith(boxes[j]), "collage pieces do not overlap");
        }
        var doc = PaintDocument.Blank(100, 100);
        doc.AddFirst([("a", Mark.Picture(Noise(50, 40), new Point(10, 10))), ("b", Mark.Picture(Noise(60, 30), new Point(20, 15)))]);
        doc.Arrange(Colors.White);
        Check(!doc.Layers[1].Mark!.Bounds.IntersectsWith(doc.Layers[2].Mark!.Bounds), "overlapping pictures are laid out side by side");
        Same(doc.Layers[0].Image!.PixelWidth, doc.Width, "the paper fits");
        doc.Undo();
        Same((doc.Width, doc.Layers[1].Mark!.Bounds.X), (100, 10.0), "in one undo step");

        // Two annotated pictures: everything drawn on one has to travel with it.
        doc = PaintDocument.Blank(900, 700);
        doc.AddFirst([("left", Mark.Picture(Noise(200, 150), new Point(20, 30))), ("dot 1", Mark.Dot("1", new Point(60, 70), 24, Colors.Red, 1, 1)), ("fill", Mark.Picture(Noise(30, 20), new Point(150, 100), Tool.Fill)),
            ("right", Mark.Picture(Noise(180, 160), new Point(640, 500))), ("dot 2", Mark.Dot("2", new Point(700, 600), 24, Colors.Red, 1, 1))]);
        Vector Offset(int drawing, int picture) => doc.Layers[drawing].Mark!.Bounds.TopLeft - doc.Layers[picture].Mark!.Bounds.TopLeft;
        var before = (Offset(2, 1), Offset(3, 1), Offset(5, 4));
        doc.Arrange(Colors.White);
        Same((Offset(2, 1), Offset(3, 1), Offset(5, 4)), before, "drawings stay on their picture");
        Check(doc.Width < 500, $"only pictures count as pieces: {doc.Width} wide");
        doc.Undo();
        Check(!doc.Dirty, "arranging is one undo step");
    }

    static void Projects()
    {
        string path = Path.Combine(Path.GetTempPath(), $"SnipPro check {Guid.NewGuid():N}.snippro");
        try
        {
            var doc = new PaintDocument(Noise(120, 90),
            [
                new Mark { Tool = Tool.Shape, Shape = ShapeKind.Star5, Fill = Colors.Yellow, Points = [new Point(5, 5), new Point(45.5, 40)], Turns = 1, Mirror = true },
                new Mark { Tool = Tool.Text, Text = "Zwei\nZeilen “ü”", Font = new TextStyle("Arial", 13.5, Bold: true), Points = [new Point(50, 10)] },
                new Mark { Tool = Tool.Brush, Size = 3, Opacity = .5, Points = [new Point(5.25, 80), new Point(60, 70), new Point(110, 85)] },
                Mark.Dot("12", new Point(90, 60), 26, Colors.Green, 1, 5),
                Mark.Picture(Noise(20, 10), new Point(70, 70)),
            ]);
            doc.SetVisible(1, false); doc.SetVisible(1, true); doc.SetOpacity(.4);
            ProjectFile.Save(doc, path);
            var back = ProjectFile.Load(path);
            Check(Imaging.Pixels(back.Flatten()).SequenceEqual(Imaging.Pixels(doc.Flatten())), "a loaded project looks exactly the same");
            Same(string.Join("|", back.Layers.Select(l => $"{l.Name},{l.Mark?.Tool},{l.Opacity},{l.Paper}")), string.Join("|", doc.Layers.Select(l => $"{l.Name},{l.Mark?.Tool},{l.Opacity},{l.Paper}")), "with the same layers");
            Check(back.Layers[2].Mark!.Text == "Zwei\nZeilen “ü”" && !back.Dirty, "text is still text");

            foreach (var (what, bytes) in new[] { ("random bytes", new byte[500]), ("a cut-off file", File.ReadAllBytes(path)[..300]) })
            {
                File.WriteAllBytes(path, bytes);
                try { ProjectFile.Load(path); Check(false, what + " must be refused"); }
                catch (InvalidDataException) { Check(true, what); }
            }
            foreach (var json in new[] { "{}", "null", "[1", """{"Version":1,"Width":99999999,"Height":5,"Active":0,"Layers":[{"Name":"a"}]}""", """{"Version":1,"Width":5,"Height":5,"Active":0,"Layers":[{"Name":"a","Visible":true,"Opacity":1,"Mark":{"Tool":"Shape","Points":[]}}]}""", """{"Version":1,"Width":5,"Height":5,"Active":0,"Layers":[{"Name":"a","Image":"../x.png","Opacity":1}]}""" })
            {
                using (var zip = new System.IO.Compression.ZipArchive(File.Create(path), System.IO.Compression.ZipArchiveMode.Create))
                using (var writer = new StreamWriter(zip.CreateEntry("picture.json").Open())) writer.Write(json);
                try { ProjectFile.Load(path); Check(false, "must be refused: " + json); }
                catch (InvalidDataException) { Check(true, json); }
            }

            // A project from a stranger must not make Windows fetch something, or fill the memory.
            string Opened(string color, string font, int side = 8)
            {
                using (var zip = new System.IO.Compression.ZipArchive(File.Create(path), System.IO.Compression.ZipArchiveMode.Create))
                {
                    using (var picture = zip.CreateEntry("1.png").Open()) picture.Write(PngOfSize(side));
                    using var writer = new StreamWriter(zip.CreateEntry("picture.json").Open());
                    writer.Write(System.Text.Json.JsonSerializer.Serialize(new { Version = 1, Width = 8, Height = 8, Active = 0, Layers = new object[] {
                        new { Name = "a", Opacity = 1, Image = "1.png" },
                        new { Name = "b", Opacity = 1, Mark = new { Tool = "Text", Text = "x", Color = color, Font = new { Family = font, Size = 9 }, Points = new[] { "1,1" } } } } }));
                }
                try { return $"{ProjectFile.Load(path).Layers.Count} layers"; }
                catch (InvalidDataException e) { return e.InnerException?.Message ?? "damaged"; }
            }
            Same(Opened("#FFFF0000", "Arial"), "2 layers", "a harmless project opens");
            Same(Opened("ContextColor file://server/x.icc 1.0,0.5", "Arial"), "Not a color", "a color that names a file is refused");
            foreach (var font in new[] { @"\\server\x\#A", "file://server/x/#A", "http://server/#A", "./#A" }) Same(Opened("#FFFF0000", font), "damaged", $"the font {font} is refused");
            Same(Opened("#FFFF0000", "Arial", 40_000), "Too many pixels", "a tiny file with a huge picture is refused");
        }
        finally { File.Delete(path); }
    }

    /// <summary>A small PNG whose header claims another size.</summary>
    static byte[] PngOfSize(int side)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(Noise(8, 8)) } };
        var memory = new MemoryStream();
        encoder.Save(memory);
        var png = memory.ToArray();
        foreach (int at in new[] { 16, 20 }) System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(at), side);
        // The header is only believed with the right checksum.
        uint crc = ~0u;
        foreach (byte b in png.AsSpan(12, 17)) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), ~crc);
        return png;
    }

    static BitmapSource Noise(int width, int height)
    {
        var random = new Random(1);
        return Imaging.FromPixels([.. Enumerable.Range(0, width * height).Select(_ => random.Next() | unchecked((int)0xFF000000))], width, height);
    }
}

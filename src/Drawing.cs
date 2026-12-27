using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

enum Tool { Move, Select, Lasso, Pencil, Brush, Calligraphy, Highlighter, Airbrush, Eraser, Fill, Picker, Text, Shape, Number, Zoom, Redact, Focus }

/// <summary>How a redacted area hides what lies below it. Pixelate and Blur are for looks: what is left of a text can sometimes be guessed.</summary>
enum Cover { Solid, Pixelate, Blur }

enum ShapeKind
{
    Line, Arrow, Curve, Polygon, Rectangle, RoundedRectangle, Ellipse, Triangle, RightTriangle, Diamond, Pentagon, Hexagon,
    ArrowRight, ArrowLeft, ArrowUp, ArrowDown, Star4, Star5, Star6, RoundedCallout, OvalCallout, CloudCallout, Heart, Lightning
}

enum Turn { Left, Right, FlipHorizontal, FlipVertical }

/// <summary>
/// One element on a picture: a stroke, shape, text, numbered dot or placed image. Shared by the snip overlay and the editor.
/// A mark is only changed while it is being drawn. Once it is part of a picture, edits are made on a <see cref="Clone"/>,
/// because undo steps share the old one.
/// </summary>
sealed class Mark
{
    public Tool Tool;
    public ShapeKind Shape;
    public Color Color = Colors.Red;
    /// <summary>Interior colour of a shape; null draws the outline only.</summary>
    public Color? Fill;
    public bool Outline = true;
    public double Size = 4;
    public double Opacity = 1;
    public List<Point> Points = [];
    /// <summary>A polygon that is still being clicked out is open.</summary>
    public bool Closed = true;
    /// <summary>When set, the mark is this image stretched over its two corner points.</summary>
    public BitmapSource? Image;
    public string Text = "";
    public TextStyle Font = new("Segoe UI", 20);
    /// <summary>Dots placed in one go share a number, so the next label can follow the last one that still exists.</summary>
    public int Series;
    /// <summary>How the content sits in its box: mirrored first, then turned clockwise by this many quarter turns.</summary>
    public int Turns;
    public bool Mirror;
    /// <summary>Degrees clockwise that all this is turned around the middle of its <see cref="Frame"/>. Only what is drawn into a box has an angle; lines and strokes turn their points instead.</summary>
    public double Angle;
    /// <summary>Width at which text goes on in the next line. Null makes the box as wide as the text.</summary>
    public double? Wrap;

    /// <summary>Only for a redacted area.</summary>
    public Cover Cover;

    [JsonIgnore] public bool IsText => Tool == Tool.Text && Image == null;
    [JsonIgnore] public bool IsNumber => Tool == Tool.Number && Image == null;
    /// <summary>Edited by dragging its points instead of a box around it.</summary>
    [JsonIgnore] public bool HasPointHandles => Image == null && Tool == Tool.Shape && Shape is ShapeKind.Line or ShapeKind.Arrow or ShapeKind.Curve or ShapeKind.Polygon;
    /// <summary>A redacted area.</summary>
    [JsonIgnore] public bool IsCover => Tool == Tool.Redact && Image == null;
    /// <summary>An area of a video that the picture zooms in on. It is never drawn itself.</summary>
    [JsonIgnore] public bool IsFocus => Tool == Tool.Focus && Image == null;
    /// <summary>Made by dragging from one point to another.</summary>
    [JsonIgnore] public bool IsSpanned => IsCover || IsFocus || Tool == Tool.Shape && Image == null;
    /// <summary>Drawn into its box, as opposed to along its points.</summary>
    bool IsBoxed => Image != null || IsText || IsNumber || IsCover || IsFocus || (Tool == Tool.Shape && !HasPointHandles);

    /// <summary>A placed picture or window, as opposed to pixels that were painted, such as fills and airbrush strokes.</summary>
    [JsonIgnore] public bool IsPicture => Image != null && Tool == Tool.Move;

    /// <param name="tool">What painted the pixels; <see cref="Tool.Move"/> for a placed picture.</param>
    public static Mark Picture(BitmapSource image, Point at, Tool tool = Tool.Move) =>
        new() { Tool = tool, Image = image, Points = [at, new Point(at.X + image.PixelWidth, at.Y + image.PixelHeight)] };

    /// <summary>A dot of the given diameter centred on a point.</summary>
    public static Mark Dot(string label, Point centre, double diameter, Color color, double opacity, int series) => new()
    {
        Tool = Tool.Number, Text = label, Color = color, Opacity = opacity, Series = series, Size = diameter,
        Points = [centre - new Vector(diameter, diameter) / 2, centre + new Vector(diameter, diameter) / 2],
    };

    /// <summary>A redacted area. It starts out black, whatever color the pen has.</summary>
    public static Mark Redaction(Cover cover, Point at) => new() { Tool = Tool.Redact, Shape = ShapeKind.Rectangle, Cover = cover, Color = Colors.Black, Points = [at, at] };

    public Mark Clone()
    {
        var copy = (Mark)MemberwiseClone();
        copy.Points = [.. Points];
        return copy;
    }

    /// <summary>A changed copy.</summary>
    public Mark With(Action<Mark> change)
    {
        var copy = Clone();
        change(copy);
        return copy;
    }

    /// <summary>A copy with another text or look. A turned text would swing away when it grows, because its middle moves, so its first corner is held.</summary>
    public Mark Edited(Action<Mark> change) => With(m =>
    {
        change(m);
        if (IsText) m.Reseat(Frame);
    });

    public Mark Moved(Vector by) => With(m => m.Shift(by));

    void Shift(Vector by) { for (int i = 0; i < Points.Count; i++) Points[i] += by; }

    public static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>A point turned clockwise around another. Quarter turns are exact.</summary>
    public static Point Spin(Point p, double degrees, Point around)
    {
        var (sin, cos) = ((degrees % 360 + 360) % 360) switch { 0 => (0.0, 1.0), 90 => (1, 0), 180 => (0, -1), 270 => (-1, 0), var d => Math.SinCos(d * Math.PI / 180) };
        var v = p - around;
        return new Point(around.X + v.X * cos - v.Y * sin, around.Y + v.X * sin + v.Y * cos);
    }

    /// <summary>The frame was changed as if nothing was turned. This puts it where it belongs when the old one was turned around its own middle.</summary>
    void Reseat(Rect old)
    {
        if (Angle == 0) return;
        var middle = Middle(Frame);
        Shift(Spin(middle, Angle, Middle(old)) - middle);
    }

    /// <summary>Turned by any angle around a point. Dots only go round it, so that their labels stay upright.</summary>
    public Mark Rotated(double degrees, Point around) => With(m =>
    {
        if (!IsBoxed) { m.Points = [.. Points.Select(p => Spin(p, degrees, around))]; return; }
        var middle = Middle(Frame);
        m.Shift(Spin(middle, degrees, around) - middle);
        if (!IsNumber) m.Angle = Math.Round(((Angle + degrees) % 360 + 360) % 360, 3) % 360;
    });

    /// <summary>Hands full quarter turns over to <see cref="Turns"/>, which keeps pictures sharp.</summary>
    public Mark Settled() => Angle == 0 || Angle % 90 != 0 ? this : With(m =>
    {
        int quarters = (int)Angle / 90;
        var middle = Middle(Frame);
        var size = quarters % 2 == 0 ? Frame.Size : new Size(Frame.Height, Frame.Width);
        m.Angle = 0;
        m.Turns = (Turns + quarters) % 4;
        m.SetCorners(new Point(Math.Round(middle.X - size.Width / 2), Math.Round(middle.Y - size.Height / 2)), size);
    });

    void SetCorners(Point at, Size size) => Points = IsText ? [at] : [at, at + new Vector(size.Width, size.Height)];

    public Mark Scaled(double x, double y) => With(m =>
    {
        double even = Math.Sqrt(x * y);
        for (int i = 0; i < m.Points.Count; i++) m.Points[i] = new Point(m.Points[i].X * x, m.Points[i].Y * y);
        m.Size *= even;
        m.Font = m.Font with { Size = m.Font.Size * even };
        m.Wrap *= even;
        if (Angle == 0) return;
        // A turned box would have to be slanted to follow uneven scaling. It keeps its proportions and only its middle follows exactly.
        var middle = Middle(Frame);
        var size = IsText ? m.Frame.Size : new Size(Frame.Width * even, Frame.Height * even);
        if (IsCover)
        {
            // Large enough for the slanted shape, or what it hides would stick out.
            Vector From(Point corner)
            {
                var (at, center) = (Spin(corner, Angle, middle), new Point(middle.X * x, middle.Y * y));
                return Spin(new Point(at.X * x, at.Y * y), -Angle, center) - center;
            }
            var (a, b) = (From(Frame.TopLeft), From(Frame.TopRight));
            size = new Size(2 * Math.Max(Math.Abs(a.X), Math.Abs(b.X)), 2 * Math.Max(Math.Abs(a.Y), Math.Abs(b.Y)));
        }
        m.SetCorners(new Point(middle.X * x - size.Width / 2, middle.Y * y - size.Height / 2), size);
    });

    /// <summary>Turns the mark together with an area of the given size that has its corner at 0,0.</summary>
    public Mark Turned(Turn turn, double width, double height) => With(m =>
    {
        Point Map(Point p) => turn switch
        {
            Turn.Right => new Point(height - p.Y, p.X),
            Turn.Left => new Point(p.Y, width - p.X),
            Turn.FlipHorizontal => new Point(width - p.X, p.Y),
            _ => new Point(p.X, height - p.Y),
        };
        var old = Frame;
        if (IsBoxed)
        {
            var box = new Rect(Map(old.TopLeft), Map(old.BottomRight));
            m.Points = IsText ? [box.TopLeft] : [box.TopLeft, box.BottomRight];
        }
        else m.Points = [.. Points.Select(Map)];
        if (IsNumber) return; // Labels stay upright.
        (m.Turns, m.Mirror) = turn switch
        {
            Turn.Right => ((Turns + 1) % 4, Mirror),
            Turn.Left => ((Turns + 3) % 4, Mirror),
            Turn.FlipHorizontal => ((4 - Turns) % 4, !Mirror),
            _ => ((6 - Turns) % 4, !Mirror),
        };
        if (turn is Turn.FlipHorizontal or Turn.FlipVertical) m.Angle = (360 - Angle) % 360;
    });

    /// <summary>Turns the mark on the spot.</summary>
    public Mark Turned(Turn turn)
    {
        var old = Bounds;
        var turned = Moved(-(Vector)old.TopLeft).Turned(turn, old.Width, old.Height);
        var box = turned.Bounds;
        var centred = old.TopLeft + new Vector((old.Width - box.Width) / 2, (old.Height - box.Height) / 2);
        return turned.Moved(new Vector(Math.Round(centred.X - box.X), Math.Round(centred.Y - box.Y)));
    }

    /// <summary>What the layer list calls it.</summary>
    public string Describe() => this switch
    {
        { Image: not null } => "Picture",
        { IsText: true } => Text.Split('\n')[0] is var line && line.Length > 16 ? line[..16] + "…" : line,
        { IsNumber: true } => "Dot " + Text,
        { Tool: Tool.Shape } => Shapes.Name(Shape),
        { IsFocus: true } => "Zoom",
        _ => Tool.ToString(),
    };

    /// <summary>Upright box around all of the mark. The same as its <see cref="Frame"/> unless it is turned.</summary>
    [JsonIgnore]
    public Rect Bounds
    {
        get
        {
            var frame = Frame;
            if (Angle == 0) return frame;
            var box = Rect.Empty;
            foreach (var corner in new[] { frame.TopLeft, frame.TopRight, frame.BottomRight, frame.BottomLeft }) box.Union(Spin(corner, Angle, Middle(frame)));
            return box;
        }
    }

    /// <summary>The bounds with room for outlines, which reach past the points they run through.</summary>
    [JsonIgnore]
    public Rect Extent
    {
        get
        {
            if (IsCover) return CoveredShape.Bounds;
            var own = Bounds;
            if (Image == null && !IsText && !IsNumber) own.Inflate(Size * 2 + 8, Size * 2 + 8);
            return own;
        }
    }

    /// <summary>What a redacted area hides, before it is turned: always whole pixels, or the ones at its edges would shine through.</summary>
    [JsonIgnore]
    public Rect Covered
    {
        get
        {
            var frame = Frame;
            return Angle != 0 ? Rect.Inflate(frame, 1, 1)
                : new Rect(new Point(Math.Floor(frame.Left), Math.Floor(frame.Top)), new Point(Math.Ceiling(frame.Right), Math.Ceiling(frame.Bottom)));
        }
    }

    [JsonIgnore] public Geometry CoveredShape => new RectangleGeometry(Covered) { Transform = Angle == 0 ? Transform.Identity : TurnTransform() };

    /// <summary>Where the first corner of the frame lies on the paper.</summary>
    [JsonIgnore] public Point Corner => Spin(Frame.TopLeft, Angle, Middle(Frame));

    /// <summary>The box of the mark before it is turned by its <see cref="Angle"/>. Setting it moves and scales the mark to fit.</summary>
    [JsonIgnore]
    public Rect Frame
    {
        get
        {
            if (IsText)
            {
                var size = TextSize();
                return new Rect(Points[0], Turns % 2 == 0 ? size : new Size(size.Height, size.Width));
            }
            var box = new Rect(Points[0], Points[0]);
            foreach (var p in Points) box.Union(p);
            return box;
        }
        set
        {
            var old = Frame;
            // Text scales through its font size, so only the height of the new box matters.
            if (IsText && Math.Abs(value.Height - old.Height) > 0.01)
            {
                double size = Math.Clamp(Font.Size * value.Height / old.Height, 4, 1000);
                Wrap *= size / Font.Size;
                Font = Font with { Size = size };
            }
            double sx = old.Width > 0 ? value.Width / old.Width : 1, sy = old.Height > 0 ? value.Height / old.Height : 1;
            for (int i = 0; i < Points.Count; i++)
                Points[i] = new Point(value.X + (Points[i].X - old.X) * sx, value.Y + (Points[i].Y - old.Y) * sy);
        }
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------

    public void Draw(DrawingContext dc)
    {
        if (Points.Count == 0 || IsFocus) return;
        if (IsCover) { DrawCover(dc, null); return; }
        var brush = new SolidColorBrush(Color);
        // The group opacity keeps a stroke even where it crosses itself.
        dc.PushOpacity(Tool == Tool.Highlighter ? Opacity * 0.4 : Opacity);
        if (Angle != 0) dc.PushTransform(TurnTransform());
        if (Image != null || IsText || (IsBoxed && !IsNumber)) DrawPosed(dc, brush);
        else if (IsNumber) DrawDot(dc, brush);
        else if (Tool == Tool.Shape) DrawShape(dc, brush, Bounds);
        else if (Tool == Tool.Calligraphy) dc.DrawGeometry(brush, null, Nib(Points, Size));
        else
        {
            var cap = Tool == Tool.Brush ? PenLineCap.Round : PenLineCap.Square;
            if (Points.TrueForAll(p => p == Points[0]))
            {
                if (cap == PenLineCap.Round) dc.DrawEllipse(brush, null, Points[0], Size / 2, Size / 2);
                else dc.DrawRectangle(brush, null, new Rect(Points[0].X - Size / 2, Points[0].Y - Size / 2, Size, Size));
            }
            else dc.DrawGeometry(null, MakePen(brush, cap), Freehand(Points, smooth: Tool != Tool.Pencil));
        }
        if (Angle != 0) dc.Pop();
        dc.Pop();
    }

    /// <summary>Draws a redacted area. All opacities are ignored here, because each of them would let through what it is meant to hide.</summary>
    /// <param name="look">The few colors that are left of what lies below. Without them the area is plain, so whoever does not know what is below can't give it away.</param>
    public void DrawCover(DrawingContext dc, BitmapSource? look)
    {
        if (Angle != 0) dc.PushTransform(TurnTransform());
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(Color.R, Color.G, Color.B)), null, Covered);
        if (look != null)
        {
            Imaging.DrawScaled(dc, look, Covered, BitmapScalingMode.NearestNeighbor);
            if (Cover == Cover.Blur) Imaging.DrawScaled(dc, look, Covered, BitmapScalingMode.HighQuality);
        }
        if (Angle != 0) dc.Pop();
    }

    RotateTransform TurnTransform() => new(Angle, Middle(Frame).X, Middle(Frame).Y);

    /// <summary>Draws box content, turned and mirrored as asked.</summary>
    void DrawPosed(DrawingContext dc, Brush brush)
    {
        var box = Frame;
        bool posed = Turns != 0 || Mirror;
        if (posed)
        {
            var size = Turns % 2 == 0 ? box.Size : new Size(box.Height, box.Width);
            dc.PushTransform(new MatrixTransform(Pose(box, size)));
            box = new Rect(size);
        }
        if (Image != null && Angle != 0) Imaging.DrawScaled(dc, Image, box, BitmapScalingMode.HighQuality);
        else if (Image != null) dc.DrawImage(Image, box);
        // WPF starts right-to-left text at its right end, but only when no width is set.
        else if (IsText) dc.DrawText(Layout(), IsRightToLeft(Text) && Wrap == null ? box.TopRight : box.TopLeft);
        else DrawShape(dc, brush, box);
        if (posed) dc.Pop();
    }

    /// <summary>Maps upright content of the given size, with its corner at 0,0, into the box.</summary>
    Matrix Pose(Rect box, Size size)
    {
        // Written out instead of Matrix.Rotate, whose rounding errors would blur pictures.
        var (cos, sin) = Turns switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
        int m = Mirror ? -1 : 1;
        double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2, w = size.Width / 2, h = size.Height / 2;
        return new Matrix(m * cos, m * sin, -sin, cos, cx - m * cos * w + sin * h, cy - m * sin * w - cos * h);
    }

    void DrawDot(DrawingContext dc, Brush brush)
    {
        var box = Bounds;
        var centre = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        double side = Math.Min(box.Width, box.Height), ring = Math.Max(1, side * 0.06);
        dc.DrawEllipse(brush, new Pen(Brushes.White, ring), centre, (box.Width - ring) / 2, (box.Height - ring) / 2);
        var ink = Color.R * 0.3 + Color.G * 0.59 + Color.B * 0.11 > 150 ? Brushes.Black : Brushes.White;
        FormattedText Label(double size) => new(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Math.Max(1, size), ink, 1);
        var text = Label(side * 0.58);
        // Long labels shrink to stay inside.
        if (text.Width > side * 0.78) text = Label(side * 0.58 * side * 0.78 / text.Width);
        dc.DrawText(text, new Point(centre.X - text.Width / 2, centre.Y - text.Height / 2));
    }

    Pen MakePen(Brush brush, PenLineCap cap = PenLineCap.Round, PenLineJoin join = PenLineJoin.Round) =>
        new(brush, Size) { StartLineCap = cap, EndLineCap = cap, LineJoin = join };

    FormattedText Layout(string content)
    {
        var text = new FormattedText(content, CultureInfo.CurrentCulture, IsRightToLeft(Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Font.Typeface, Font.Size, new SolidColorBrush(Color), 1);
        if (Font.Underline) text.SetTextDecorations(TextDecorations.Underline);
        if (Wrap is { } width) text.MaxTextWidth = width;
        return text;
    }

    FormattedText Layout()
    {
        var text = Layout(Text);
        // A word that is wider than the box would stick out. While typing it is broken anywhere, so the drawing has to do the same.
        return Wrap is { } width && text.MinWidth > width ? Layout(Regex.Replace(Text, @"\S+", word => BreakWord(word.Value, width))) : text;
    }

    string BreakWord(string word, double width)
    {
        if (Layout(word).MinWidth <= width) return word;
        var lines = new List<string> { "" };
        for (var letters = StringInfo.GetTextElementEnumerator(word); letters.MoveNext();)
        {
            string longer = lines[^1] + letters.GetTextElement();
            if (lines[^1] != "" && Layout(longer).MinWidth > width) lines.Add(letters.GetTextElement()); else lines[^1] = longer;
        }
        return string.Join('\n', lines);
    }

    Size TextSize() => Layout() is var t ? new Size(Wrap ?? Math.Max(1, t.WidthIncludingTrailingWhitespace), Math.Max(1, t.Height)) : default;

    bool IsOpen => Shape is ShapeKind.Line or ShapeKind.Curve or ShapeKind.Arrow || !Closed;

    void DrawShape(DrawingContext dc, Brush brush, Rect box)
    {
        if (Points.Count < 2) return;
        if (Shape == ShapeKind.Arrow)
        {
            var (a, b) = (Points[0], Points[1]);
            var dir = b - a;
            if (dir.Length < 0.5) return;
            double head = Math.Min(dir.Length, Size * 3 + 8);
            dir.Normalize();
            var side = new Vector(-dir.Y, dir.X) * head * 0.45;
            var neck = b - dir * head;
            dc.DrawLine(new Pen(brush, Size) { StartLineCap = PenLineCap.Round }, a, neck + dir * 1);
            dc.DrawGeometry(brush, null, Polyline([b, neck + side, neck - side], closed: true));
            return;
        }
        var join = Shape is ShapeKind.Rectangle or ShapeKind.Triangle or ShapeKind.RightTriangle or ShapeKind.Diamond ? PenLineJoin.Miter : PenLineJoin.Round;
        var pen = Outline || IsOpen ? MakePen(brush, join: join) : null;
        dc.DrawGeometry(Fill is { } fill && !IsOpen ? new SolidColorBrush(fill) : null, pen, ShapeGeometry(box, pen?.Thickness ?? 0));
    }

    Geometry ShapeGeometry(Rect box, double pen) => Shape switch
    {
        ShapeKind.Line or ShapeKind.Arrow => new LineGeometry(Points[0], Points[1]),
        ShapeKind.Curve => new PathGeometry([new PathFigure(Points[0],
            [new QuadraticBezierSegment(Points.Count > 2 ? CurveControl(Points[0], Points[2], Points[1]) : Points[1], Points[1], true)], false)]),
        ShapeKind.Polygon => Polyline(Points, Closed),
        _ => Shapes.InBox(Shape, Inset(box, pen / 2)),
    };

    // ---- Picking and editing -----------------------------------------------------------------------------------

    /// <summary>True when the point is on something visible of this mark. The inside of an unfilled shape is not.</summary>
    public bool Hit(Point p, double reach)
    {
        if (Points.Count == 0) return false;
        p = Unturned(p);
        if (Image != null || IsText || IsNumber || IsCover || IsFocus) return Frame.Contains(p);
        if (Tool == Tool.Shape)
        {
            var geometry = PosedGeometry();
            return (Outline || IsOpen) && geometry.StrokeContains(new Pen(null, Size + 2 * reach), p) || Fill != null && !IsOpen && geometry.FillContains(p);
        }
        if (Points.TrueForAll(q => q == Points[0])) return (p - Points[0]).Length <= Size / 2 + reach;
        return Freehand(Points, smooth: Tool != Tool.Pencil).StrokeContains(new Pen(null, Size + 2 * reach), p);
    }

    /// <summary>True inside a closed shape, filled or not.</summary>
    public bool Encloses(Point p) => Image == null && Tool == Tool.Shape && !IsOpen && PosedGeometry().FillContains(Unturned(p));

    /// <summary>A point of the paper as if the mark was not turned.</summary>
    Point Unturned(Point p) => Angle == 0 ? p : Spin(p, -Angle, Middle(Frame));

    Geometry PosedGeometry()
    {
        var box = Frame;
        if (!IsBoxed || (Turns == 0 && !Mirror)) return ShapeGeometry(box, 0);
        var size = Turns % 2 == 0 ? box.Size : new Size(box.Height, box.Width);
        return new GeometryGroup { Children = { ShapeGeometry(new Rect(size), 0) }, Transform = new MatrixTransform(Pose(box, size)), FillRule = FillRule.Nonzero };
    }

    /// <summary>Dots have nothing to turn, and lines are turned by their ends.</summary>
    bool HasKnob => !IsNumber && !IsFocus && !(HasPointHandles && Shape is ShapeKind.Line or ShapeKind.Arrow);

    /// <summary>Text and dots only scale evenly, so they get corner handles only. Two more at the sides of a text set where its lines break.</summary>
    IEnumerable<(int Index, Point At)> Handles() => HasPointHandles
        ? Points.Select((p, i) => (i, p))
        : Box.Handles(Frame).Select((p, i) => (i, p)).Where(h => h.i % 2 == 0 || !IsNumber && (!IsText || IsSide(h.i)));

    /// <summary>Left and right as seen by the reader of the text.</summary>
    bool IsSide(int handle) => handle % 4 == (Turns % 2 == 0 ? 3 : 1);

    /// <summary>Number of the handle at a point, <see cref="Box.Knob"/> for the one that turns it, or -1.</summary>
    /// <param name="px">Size of one screen pixel.</param>
    public int HandleAt(Point p, double px)
    {
        // The grips of a small mark cover all of it. Its middle stays free, or it could be sized but never moved.
        bool body = !HasPointHandles && Hit(p, 0);
        p = Unturned(p);
        if (body && Rect.Inflate(Frame, -Frame.Width / 4, -Frame.Height / 4).Contains(p)) return -1;
        // The closest one, because those of a small mark overlap.
        if (Handles().Where(h => Math.Abs(h.At.X - p.X) <= 7 * px && Math.Abs(h.At.Y - p.Y) <= 7 * px).OrderBy(h => (h.At - p).Length).Select(h => (int?)h.Index).FirstOrDefault() is { } grip) return grip;
        return HasKnob && Box.IsOnKnob(Frame, p, px) ? Box.Knob : -1;
    }

    public Cursor HandleCursor(int handle) => handle == Box.Knob ? Cursors.Hand : HasPointHandles ? Cursors.SizeAll : Box.CursorFor((handle + (int)Math.Round(Angle / 45)) % 8);

    /// <summary>A copy with one handle dragged. Pictures, text and dots keep their proportions unless Shift is held; shapes only with Shift.</summary>
    public Mark DragHandle(int handle, Vector by, bool shift) => With(m =>
    {
        if (HasPointHandles)
        {
            var end = Points[handle] + by;
            m.Points[handle] = shift ? Constrain(Points[handle == 0 ? 1 : handle - 1], end, Shape) : end;
            return;
        }
        var old = Frame;
        by = (Vector)Spin((Point)by, -Angle, default);
        var box = Box.Resize(old, handle, by, KeepsRatio(shift));
        if (IsText && handle % 2 == 1)
        {
            m.Wrap = Math.Max(Font.Size, handle switch { 3 => old.Width + by.X, 7 => old.Width - by.X, 5 => old.Height + by.Y, _ => old.Height - by.Y });
            var size = m.Frame.Size;
            box = new Rect(new Point(handle == 7 ? old.Right - size.Width : old.X, handle == 1 ? old.Bottom - size.Height : old.Y), size);
        }
        if (box.Width < 1 || box.Height < 1) return;
        m.Frame = box;
        m.Reseat(old);
    });

    /// <summary>A copy turned by dragging its knob.</summary>
    public Mark TurnedByKnob(Point from, Point to, bool steps, bool free) => Rotated(Box.Turning(Middle(Frame), from, to, Angle, steps, free), Middle(Frame));

    public bool KeepsRatio(bool shift) => IsText || IsNumber || IsFocus || (Image != null ? !shift : shift);

    /// <summary>Frame and handles of a picked mark.</summary>
    /// <param name="knob">False while it is still being drawn.</param>
    public void DrawHandles(DrawingContext dc, double px, bool knob = true)
    {
        if (Angle != 0) dc.PushTransform(TurnTransform());
        if (!HasPointHandles) Box.DrawFrame(dc, Frame, px, handles: false);
        foreach (var (_, at) in Handles()) Box.DrawHandle(dc, at, px);
        if (knob && HasKnob) Box.DrawKnob(dc, Frame, px);
        if (Angle != 0) dc.Pop();
    }

    // ---- Geometry ----------------------------------------------------------------------------------------------

    /// <summary>Control point that makes a quadratic curve pass through the point the user dragged.</summary>
    static Point CurveControl(Point a, Point through, Point b) => new(2 * through.X - (a.X + b.X) / 2, 2 * through.Y - (a.Y + b.Y) / 2);

    /// <summary>Keeps the outline inside the box, so its edges land on whole pixels.</summary>
    static Rect Inset(Rect r, double by) =>
        r.Width > 2 * by && r.Height > 2 * by ? new Rect(r.X + by, r.Y + by, r.Width - 2 * by, r.Height - 2 * by) : r;

    static StreamGeometry Polyline(IReadOnlyList<Point> pts, bool closed)
    {
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(pts[0], true, closed);
            c.PolyLineTo([.. pts.Skip(1)], true, true);
        }
        return geo;
    }

    /// <summary>Freehand path. Smoothing runs curves through the midpoints of the recorded mouse positions.</summary>
    static StreamGeometry Freehand(List<Point> pts, bool smooth)
    {
        if (!smooth || pts.Count < 3) return Polyline(pts, false);
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(pts[0], false, false);
            for (int i = 1; i < pts.Count - 1; i++)
                c.QuadraticBezierTo(pts[i], new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2), true, true);
            c.LineTo(pts[^1], true, true);
        }
        return geo;
    }

    /// <summary>Area swept by a slanted flat nib.</summary>
    static StreamGeometry Nib(List<Point> pts, double size)
    {
        var half = new Vector(0.7071, -0.7071) * Math.Max(1, size) / 2;
        var thick = new Vector(0.5, 0.5);
        var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = geo.Open())
        {
            void Quad(Point p, Point q, Point r, Point s)
            {
                // All pieces need the same winding, or overlaps would cancel out into holes.
                if (Vector.CrossProduct(q - p, r - q) < 0) (q, s) = (s, q);
                c.BeginFigure(p, true, true);
                c.PolyLineTo([q, r, s], true, true);
            }
            for (int i = 0; i < pts.Count; i++)
            {
                Quad(pts[i] - half - thick, pts[i] + half - thick, pts[i] + half + thick, pts[i] - half + thick);
                if (i > 0) Quad(pts[i - 1] - half, pts[i - 1] + half, pts[i] + half, pts[i] - half);
            }
        }
        return geo;
    }

    /// <summary>End point after applying Shift: squares for boxes, 45° steps for lines.</summary>
    public static Point Constrain(Point start, Point p, ShapeKind shape)
    {
        var d = p - start;
        if (shape is ShapeKind.Line or ShapeKind.Arrow or ShapeKind.Curve or ShapeKind.Polygon)
        {
            double angle = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4)) * (Math.PI / 4);
            return start + new Vector(Math.Cos(angle), Math.Sin(angle)) * d.Length;
        }
        double side = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        return start + new Vector(d.X < 0 ? -side : side, d.Y < 0 ? -side : side);
    }
}

sealed record TextStyle(string Family, double Size, bool Bold = false, bool Italic = false, bool Underline = false)
{
    [JsonIgnore]
    public Typeface Typeface => new(new FontFamily(Family), Italic ? FontStyles.Italic : FontStyles.Normal,
        Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
}

static class Shapes
{
    /// <summary>Outlines in a 100×100 box, stretched over whatever box the user drags.</summary>
    static readonly Dictionary<ShapeKind, string> Paths = new()
    {
        [ShapeKind.Triangle] = "M50,0 L100,100 H0 Z",
        [ShapeKind.RightTriangle] = "M0,0 L100,100 H0 Z",
        [ShapeKind.Diamond] = "M50,0 L100,50 L50,100 L0,50 Z",
        [ShapeKind.Pentagon] = "M50,0 L100,38 L81,100 H19 L0,38 Z",
        [ShapeKind.Hexagon] = "M25,0 H75 L100,50 L75,100 H25 L0,50 Z",
        [ShapeKind.ArrowRight] = "M0,27 H55 V0 L100,50 L55,100 V73 H0 Z",
        [ShapeKind.ArrowLeft] = "M100,27 H45 V0 L0,50 L45,100 V73 H100 Z",
        [ShapeKind.ArrowUp] = "M27,100 V45 H0 L50,0 L100,45 H73 V100 Z",
        [ShapeKind.ArrowDown] = "M27,0 V55 H0 L50,100 L100,55 H73 V0 Z",
        [ShapeKind.Star4] = "M50,0 L62,38 L100,50 L62,62 L50,100 L38,62 L0,50 L38,38 Z",
        [ShapeKind.Star5] = "M50,0 L62,38 H100 L69,61 L81,100 L50,76 L19,100 L31,61 L0,38 H38 Z",
        [ShapeKind.Star6] = "M50,0 L67,25 H100 L83,50 L100,75 H67 L50,100 L33,75 H0 L17,50 L0,25 H33 Z",
        [ShapeKind.RoundedCallout] = "M12,0 H88 A12,12 0 0 1 100,12 V62 A12,12 0 0 1 88,74 H45 L22,100 V74 H12 A12,12 0 0 1 0,62 V12 A12,12 0 0 1 12,0 Z",
        [ShapeKind.OvalCallout] = "M20,69 A50,39 0 1 1 42,77 L16,100 Z",
        [ShapeKind.CloudCallout] = "M22,70 A17,17 0 0 1 10,40 A18,18 0 0 1 30,14 A20,18 0 0 1 64,10 A17,17 0 0 1 90,28 A17,17 0 0 1 88,62 A17,15 0 0 1 60,72 A20,14 0 0 1 22,70 Z " +
                                   "M26,80 A6,5 0 1 1 25.9,80 Z M14,91 A4,3.5 0 1 1 13.9,91 Z",
        [ShapeKind.Heart] = "M50,100 C10,68 0,50 0,29 C0,12 12,0 27,0 C38,0 46,6 50,16 C54,6 62,0 73,0 C88,0 100,12 100,29 C100,50 90,68 50,100 Z",
        [ShapeKind.Lightning] = "M38,0 L66,28 L56,33 L82,58 L72,63 L100,100 L45,72 L56,66 L25,48 L38,41 L0,16 Z",
    };

    public static Geometry InBox(ShapeKind shape, Rect r)
    {
        switch (shape)
        {
            case ShapeKind.Rectangle: return new RectangleGeometry(r);
            case ShapeKind.Ellipse: return new EllipseGeometry(r);
            case ShapeKind.RoundedRectangle:
                double radius = Math.Min(24, Math.Min(r.Width, r.Height) / 4);
                return new RectangleGeometry(r, radius, radius);
        }
        var geo = Geometry.Parse(Paths[shape]).Clone();
        geo.Transform = new MatrixTransform(r.Width / 100, 0, 0, r.Height / 100, r.X, r.Y);
        return geo;
    }

    /// <summary>"RoundedCallout" becomes "Rounded callout".</summary>
    public static string Name(ShapeKind shape) => shape switch
    {
        ShapeKind.ArrowRight => "Right arrow",
        ShapeKind.ArrowLeft => "Left arrow",
        ShapeKind.ArrowUp => "Up arrow",
        ShapeKind.ArrowDown => "Down arrow",
        ShapeKind.Star4 => "Four-point star",
        ShapeKind.Star5 => "Five-point star",
        ShapeKind.Star6 => "Six-point star",
        _ => shape.ToString() is var n ? n[0] + string.Concat(n.Skip(1).Select(c => char.IsUpper(c) ? " " + char.ToLower(c) : c.ToString())) : "",
    };

    /// <summary>Small preview for the shape gallery.</summary>
    public static Geometry Icon(ShapeKind shape) => shape switch
    {
        ShapeKind.Line => Geometry.Parse("M1,1 L15,15"),
        ShapeKind.Arrow => Geometry.Parse("M1,15 L15,1 M6,1 H15 V10"),
        ShapeKind.Curve => Geometry.Parse("M1,13 C4,-6 11,22 15,3"),
        ShapeKind.Polygon => Geometry.Parse("M2,6 L9,1 L8,7 L15,8 L11,15 L3,14 Z"),
        ShapeKind.Rectangle => new RectangleGeometry(new Rect(1, 3, 14, 10)),
        ShapeKind.RoundedRectangle => new RectangleGeometry(new Rect(1, 3, 14, 10), 3, 3),
        _ => InBox(shape, new Rect(1, 1, 14, 14)),
    };
}

/// <summary>Resize-box maths shared by the snip selection and the editor's selections.</summary>
static class Box
{
    public static readonly (double X, double Y)[] Grips = [(0, 0), (.5, 0), (1, 0), (1, .5), (1, 1), (.5, 1), (0, 1), (0, .5)];

    /// <summary>Number of the round handle above a box that turns it. Polygons number their corners, so it has to be out of their way.</summary>
    public const int Knob = 1000;

    static Point KnobAt(Rect r, double px) => new(r.X + r.Width / 2, r.Y - 26 * px);

    public static bool IsOnKnob(Rect r, Point p, double px) => (p - KnobAt(r, px)).Length <= 11 * px;

    static readonly Geometry KnobIcon = Geometry.Parse("M4.2,-2.4 A4.8,4.8 0 1 0 4.8,0.6 M4.9,-5.6 V-2.1 H1.4");

    public static void DrawKnob(DrawingContext dc, Rect r, double px)
    {
        var at = KnobAt(r, px);
        dc.DrawEllipse(Brushes.White, new Pen(Accent, 1.5 * px), at, 10 * px, 10 * px);
        dc.PushTransform(new MatrixTransform(px, 0, 0, px, at.X, at.Y));
        dc.DrawGeometry(null, new Pen(Brushes.Black, 1.3), KnobIcon);
        dc.Pop();
    }

    /// <summary>How far a drag of the knob turns, in degrees. It halts at every 45°, unless it is free, and goes in steps of 15° with Shift.</summary>
    /// <param name="start">The angle it had before.</param>
    public static double Turning(Point middle, Point from, Point to, double start, bool steps, bool free)
    {
        double angle = start + Vector.AngleBetween(from - middle, to - middle);
        double halt = steps ? Math.Round(angle / 15) * 15 : Math.Round(angle / 45) * 45;
        return (steps || !free && Math.Abs(halt - angle) < 3 ? halt : Math.Round(angle, free ? 1 : 0)) - start;
    }

    public static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x4C, 0x6F, 0xFF));

    static readonly Cursor[] GripCursors =
        [Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE, Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE];

    public static IEnumerable<Point> Handles(Rect r) => Grips.Select(g => new Point(r.X + r.Width * g.X, r.Y + r.Height * g.Y));

    /// <summary>Index of the handle under the point, or -1.</summary>
    public static int HandleAt(Rect r, Point p, double reach)
    {
        int i = 0;
        foreach (var h in Handles(r))
        {
            if (Math.Abs(h.X - p.X) <= reach && Math.Abs(h.Y - p.Y) <= reach) return i;
            i++;
        }
        return -1;
    }

    /// <summary>Handle or knob under a point, or -1.</summary>
    public static int GripAt(Rect r, Point p, double px) => HandleAt(r, p, 7 * px) is >= 0 and var handle ? handle : IsOnKnob(r, p, px) ? Knob : -1;

    public static Cursor CursorFor(int handle) => handle == Knob ? Cursors.Hand : GripCursors[handle];

    /// <summary>Drags one handle. Crossing the opposite edge flips the box over instead of giving it a negative size.</summary>
    public static Rect Resize(Rect r, int handle, Vector by, bool keepRatio = false)
    {
        var (gx, gy) = Grips[handle];
        double l = r.Left, t = r.Top, right = r.Right, b = r.Bottom;
        if (keepRatio && gx != .5 && gy != .5 && r.Width > 0 && r.Height > 0)
        {
            double scale = Math.Max(0.01, 1 + Math.Max(by.X * (gx * 2 - 1) / r.Width, by.Y * (gy * 2 - 1) / r.Height));
            by = new Vector(r.Width * (scale - 1) * (gx * 2 - 1), r.Height * (scale - 1) * (gy * 2 - 1));
        }
        if (gx == 0) l += by.X; else if (gx == 1) right += by.X;
        if (gy == 0) t += by.Y; else if (gy == 1) b += by.Y;
        return new Rect(new Point(l, t), new Point(right, b));
    }

    /// <summary>Moves a box without letting it leave the area.</summary>
    public static Rect MoveInside(Rect r, Vector by, Rect area) => new(
        Math.Clamp(r.X + by.X, area.Left, Math.Max(area.Left, area.Right - r.Width)),
        Math.Clamp(r.Y + by.Y, area.Top, Math.Max(area.Top, area.Bottom - r.Height)), r.Width, r.Height);

    /// <summary>Whole-pixel box covering r, cut to the area. Empty when they do not overlap.</summary>
    public static Int32Rect ToPixels(Rect r, int width, int height)
    {
        int l = Math.Clamp((int)Math.Round(r.Left), 0, width), t = Math.Clamp((int)Math.Round(r.Top), 0, height);
        int right = Math.Clamp((int)Math.Round(r.Right), 0, width), b = Math.Clamp((int)Math.Round(r.Bottom), 0, height);
        return right > l && b > t ? new Int32Rect(l, t, right - l, b - t) : Int32Rect.Empty;
    }

    public static Rect ToRect(this Int32Rect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>Marching-ants outline with grab handles. <paramref name="px"/> is the size of one screen pixel.</summary>
    public static void DrawFrame(DrawingContext dc, Rect r, double px, bool handles = true)
    {
        var line = new Rect(r.X - px / 2, r.Y - px / 2, r.Width + px, r.Height + px);
        dc.DrawRectangle(null, new Pen(Brushes.Black, px), line);
        dc.DrawRectangle(null, new Pen(Brushes.White, px) { DashStyle = new DashStyle([4, 4], 0), DashCap = PenLineCap.Flat }, line);
        if (handles) foreach (var h in Handles(r)) DrawHandle(dc, h, px);
    }

    public static void DrawHandle(DrawingContext dc, Point at, double px) =>
        dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent, 1.5 * px),
            new Rect(at.X - 4 * px, at.Y - 4 * px, 8 * px, 8 * px), 2 * px, 2 * px);
}

// The Mac app shares this file, except for the text box.
#if WINDOWS
/// <summary>
/// Text typed straight onto the picture, used by both the overlay and the editor.
/// Its frame has the grips of a finished text, so it can already be sized and turned while typing.
/// </summary>
sealed class TextEntry
{
    readonly Canvas host;
    readonly Grid frame = new();
    readonly Action<Mark?> done;
    readonly Mark first;
    bool finished;
    /// <summary>The strip around the box that moves it. Not a grip of <see cref="Box"/>.</summary>
    public const int Edge = -1;

    public TextBox Input { get; }
    /// <summary>The text as it would be drawn right now.</summary>
    public Mark Mark { get; private set; }

    /// <param name="mark">The text to start with, with its place and look, or the dot whose label is typed. The text can be empty.</param>
    /// <param name="px">Size of one screen pixel.</param>
    /// <param name="done">Gets the finished text, or null when typing was cancelled or changed nothing.</param>
    public TextEntry(Canvas host, Mark mark, double px, Action<Mark?> done)
    {
        // Only the label of a dot is typed here, so there is nothing to move, size or turn.
        bool grips = mark.IsText;
        mark = StartOf(mark);
        (this.host, this.done, first) = (host, done, mark);
        // Nobody can type upside down.
        Mark = mark.With(m => (m.Turns, m.Mirror) = (0, false));
        Input = new TextBox
        {
            Text = mark.Text, AcceptsReturn = true, MinWidth = 40, Padding = new Thickness(0), BorderThickness = new Thickness(1),
            BorderBrush = Brushes.DodgerBlue, Background = Brushes.Transparent, MinHeight = 0,
            // A bare template keeps the theme from adding its own padding, so typed text sits where it will be drawn.
            Template = PlainTemplate, FocusVisualStyle = null,
            // The theme stretches the content of text boxes, which would justify wrapped lines.
            TextAlignment = TextAlignment.Left,
        };
        if (grips) AddGrip(Edge, px);
        frame.Children.Add(Input);
        if (grips) foreach (int handle in new[] { 0, 2, 3, 4, 6, 7, Box.Knob }) AddGrip(handle, px);
        Show();
        Input.TextChanged += (_, _) => Change(m => m.Text = Typed);
        host.Children.Add(frame);
        Input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control))
            {
                e.Handled = true;
                Finish(e.Key == Key.Enter);
            }
        };
        Input.Unloaded += (_, _) => finished = true;
        Input.Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
    }

    /// <summary>What is typed when a mark is double-clicked: the text itself, or the label of a dot.</summary>
    static Mark StartOf(Mark mark) => mark.IsText ? mark : new Mark { Tool = Tool.Text, Text = mark.Text, Color = mark.Color, Font = new TextStyle("Segoe UI", Math.Max(12, mark.Bounds.Height * 0.58), Bold: true), Points = [mark.Bounds.TopLeft] };

    string Typed => Input.Text.Replace("\r\n", "\n");

    void Finish(bool keep)
    {
        if (finished) return;
        finished = true;
        host.Children.Remove(frame);
        var text = Mark.Edited(m => m.Text = Typed.TrimEnd()).With(m => (m.Turns, m.Mirror) = (first.Turns, first.Mirror));
        static object LookOf(Mark m) => (m.Text, m.Color, m.Font, m.Wrap, m.Angle, m.Points[0]);
        // A new text that stayed empty is nothing, also when its box was sized.
        done(keep && (text.Text != "" || first.Text != "") && !LookOf(text).Equals(LookOf(first)) ? text : null);
    }

    /// <summary>Accepts what was typed and closes the box.</summary>
    public void Commit() => Finish(true);

    /// <summary>Changes the look, the text or the place.</summary>
    public void Change(Action<Mark> change)
    {
        Mark = Mark.Edited(change);
        Show();
    }

    void Show()
    {
        var font = Mark.Font;
        Input.FontFamily = new FontFamily(font.Family);
        Input.FontSize = font.Size;
        Input.FontWeight = font.Bold ? FontWeights.Bold : FontWeights.Normal;
        Input.FontStyle = font.Italic ? FontStyles.Italic : FontStyles.Normal;
        Input.TextDecorations = font.Underline ? TextDecorations.Underline : null;
        Input.Foreground = Input.CaretBrush = new SolidColorBrush(Mark.Color);
        Input.FlowDirection = IsRightToLeft(Input.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // 2 px is the text box's built-in side margin and 1 px its border.
        Input.TextWrapping = Mark.Wrap == null ? TextWrapping.NoWrap : TextWrapping.Wrap;
        Input.Width = Mark.Wrap + 6 ?? double.NaN;
        Canvas.SetLeft(frame, Mark.Corner.X - 3);
        Canvas.SetTop(frame, Mark.Corner.Y - 1);
        frame.RenderTransform = new RotateTransform(Mark.Angle, 3, 1);
    }

    void AddGrip(int handle, double px)
    {
        FrameworkElement grip;
        if (handle == Edge) grip = new Border { Background = Brushes.Transparent, Margin = new Thickness(-7 * px) };
        else if (handle == Box.Knob)
        {
            var picture = new DrawingGroup();
            // A box of no size whose knob lies at 0,0.
            using (var dc = picture.Open()) Box.DrawKnob(dc, new Rect(0, 26 * px, 0, 0), px);
            grip = new Image { Source = new DrawingImage(picture), Width = 21.5 * px, Height = 21.5 * px, Margin = new Thickness(0, -36.75 * px, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        }
        else
        {
            var (x, y) = Box.Grips[handle];
            grip = new Border
            {
                Width = 9.5 * px, Height = 9.5 * px, Margin = new Thickness(-4.75 * px), CornerRadius = new CornerRadius(2 * px), Background = Brushes.White, BorderBrush = Box.Accent, BorderThickness = new Thickness(1.5 * px),
                HorizontalAlignment = x == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = y == 0 ? VerticalAlignment.Top : y == 1 ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            };
        }
        grip.Cursor = handle == Edge ? Cursors.SizeAll : Box.CursorFor(handle);
        Mark? start = null;
        var from = default(Point);
        // Handled, so that the picture below does not take it for a click beside the text, which would end typing.
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            // The box of a short text is wider than the text, and dragging a side starts from what is seen.
            start = handle % 2 == 1 && Mark.Wrap == null ? Mark.With(m => m.Wrap = Math.Max(1, Input.ActualWidth - 6)) : Mark;
            from = e.GetPosition(host);
            grip.CaptureMouse();
        };
        grip.MouseMove += (_, e) =>
        {
            if (start == null) return;
            e.Handled = true;
            DragGrip(start, handle, from, e.GetPosition(host), Keyboard.Modifiers);
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            grip.ReleaseMouseCapture();
        };
        grip.LostMouseCapture += (_, e) =>
        {
            e.Handled = true;
            start = null;
        };
        frame.Children.Add(grip);
    }

    /// <summary>One step of dragging a grip.</summary>
    public void DragGrip(Mark start, int handle, Point from, Point to, ModifierKeys keys = ModifierKeys.None)
    {
        bool shift = keys.HasFlag(ModifierKeys.Shift);
        Mark = handle == Edge ? start.Moved(to - from) : handle == Box.Knob ? start.TurnedByKnob(from, to, shift, keys.HasFlag(ModifierKeys.Control)) : start.DragHandle(handle, to - from, shift);
        Show();
    }

    static readonly ControlTemplate PlainTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
          <Border BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" Background="{TemplateBinding Background}">
            <ScrollViewer x:Name="PART_ContentHost" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden"/>
          </Border>
        </ControlTemplate>
        """);
}
#endif

/// <summary>Works out the label of the next numbered dot.</summary>
sealed class Numbering
{
    string start = "1";
    string? typed;

    /// <summary>Marks the dots placed since the tool was picked.</summary>
    public int Series { get; private set; } = Environment.TickCount;

    /// <summary>Picking the tool starts a new sequence with the same first label as before.</summary>
    public void Restart()
    {
        Series++;
        typed = null;
    }

    /// <summary>The user asks for a certain label; counting goes on from there.</summary>
    public void Set(string label) => typed = label.Trim() == "" ? null : label.Trim();

    static Mark? Last(IEnumerable<Mark> marks, int series) => marks.LastOrDefault(m => m.IsNumber && m.Series == series);

    /// <summary>Follows the last dot of this sequence that still exists, so undo and relabelling are taken into account.</summary>
    public string Next(IEnumerable<Mark> marks) => typed ?? (Last(marks, Series) is { } last ? After(last.Text) : start);

    /// <summary>Gives out the next label.</summary>
    public string Take(IEnumerable<Mark> marks)
    {
        string label = Next(marks);
        if (Last(marks, Series) == null) start = label;
        typed = null;
        return label;
    }

    /// <summary>9 to 10, Z to AA, az to ba, "Step 3" to "Step 4". Labels ending in anything else repeat.</summary>
    public static string After(string label)
    {
        int digits = label.Length;
        while (digits > 0 && char.IsAsciiDigit(label[digits - 1])) digits--;
        if (digits < label.Length && long.TryParse(label[digits..], out long number) && number < long.MaxValue)
            return label[..digits] + (number + 1).ToString(new string('0', label.Length - digits));

        var text = label.ToCharArray();
        int i = text.Length - 1;
        for (; i >= 0 && char.IsAsciiLetter(text[i]); i--)
        {
            if (text[i] is not ('z' or 'Z')) { text[i]++; return new string(text); }
            text[i] = text[i] == 'z' ? 'a' : 'A';
        }
        // Every letter wrapped round, so the label gets one longer.
        return i == text.Length - 1 ? label : new string(text).Insert(i + 1, text[i + 1].ToString());
    }
}

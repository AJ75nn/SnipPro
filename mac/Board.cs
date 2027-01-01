using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Rendering;

namespace SnipPro;

/// <summary>
/// The picture and everything drawn on it. One unit is one pixel of the picture; whoever shows it scales it. Used by the overlay and the editor.
/// </summary>
sealed partial class Board : Decorator, ICustomHitTest
{
    enum Drag { None, Draw, Move, Resize, Turn, TextWidth, Guide, Marquee, Rub }
    Guide? newGuide;
    List<SnapLine> alignment = [];
    public bool EditorMode;
    Aids Aids => EditorMode ? Preferences.Current.Aids : Aids.None;

    // Kept between snips, so the next one starts with the same pen.
    public static Color Color { get; private set; } = Color.FromRgb(0xFF, 0x3B, 0x30);
    public static double Thickness { get; private set; } = 4;

    PaintDocument doc = null!;
    /// <summary>The layer of the picked element, or -1.</summary>
    int picked = -1;
    /// <summary>The picked element while it is dragged.</summary>
    Mark? moving;
    /// <summary>The element being drawn.</summary>
    Mark? drawing;
    TextEntry? entry;
    /// <summary>The layer whose text is being retyped, or -1.</summary>
    int retyping = -1;
    Drag drag;
    Point from;
    int handle;
    /// <summary>Holds the text box while something is typed.</summary>
    readonly Canvas paper = new();
    Point? preview;
    readonly Avalonia.Threading.DispatcherTimer hidePreview = new() { Interval = TimeSpan.FromMilliseconds(850) };

    /// <summary>A <see cref="SnipPro.Tool"/> or <see cref="ShapeKind"/>; null picks and moves.</summary>
    public object? Tool { get; private set; }
    public Numbering Numbers { get; } = new();
    /// <summary>Size of one point of the screen in pixels of the picture.</summary>
    public double Px = 1;
    /// <summary>Pixels per point of the screen that pictures come from. Pens are as thick on a sharp display as on others.</summary>
    public double Density = 1;
    /// <summary>The part of the picture that is drawn on, or null for all of it.</summary>
    public Geometry? Area;
    /// <summary>Paints on top of the picture, below the grips.</summary>
    public Action<DrawingContext>? Over;
    /// <summary>Something else is picked, or drawn, or the pen has changed.</summary>
    public event Action? Changed;

    public Board(PaintDocument doc)
    {
        Focusable = true;
        FocusAdorner = null;
        Child = paper;
        hidePreview.Tick += (_, _) => ClearPreview();
        PointerExited += (_, _) => ClearPreview();
        PointerPressed += (_, _) => ClearPreview();
        PointerMoved += (_, e) =>
        {
            if (preview == null) return;
            preview = PixelAt(e);
            InvalidateVisual();
        };
        PointerWheelChanged += (_, e) =>
        {
            if (drag != Drag.None || e.Delta.Y == 0 || (Tool == null && Picked == null) || Tool is SnipPro.Tool.Select or SnipPro.Tool.Lasso or SnipPro.Tool.Picker or SnipPro.Tool.Fill or Cover) return;
            SetPen(Color, Thickness + Math.Sign(e.Delta.Y));
            e.Handled = true;
            if (PreviewDiameter == 0) return;
            preview = PixelAt(e);
            hidePreview.Stop();
            hidePreview.Start();
            InvalidateVisual();
        };
        Doc = doc;
    }

    internal double PreviewDiameter => Tool is SnipPro.Tool.Brush or SnipPro.Tool.Highlighter or SnipPro.Tool.Pencil or SnipPro.Tool.Calligraphy or SnipPro.Tool.Eraser or SnipPro.Tool.Airbrush
        ? Tool is SnipPro.Tool.Airbrush ? 2 * Imaging.SprayRadius(PenSize(false)) : PenSize(Tool is SnipPro.Tool.Highlighter) : 0;

    void ClearPreview()
    {
        if (preview == null) return;
        hidePreview.Stop();
        preview = null;
        InvalidateVisual();
    }

    public PaintDocument Doc
    {
        get => doc;
        set
        {
            CommitText();
            if (doc != null) doc.Changed -= Refresh;
            ResetGesture();
            doc = value;
            doc.Changed += Refresh;
            picked = -1;
            Refresh();
        }
    }

    void Refresh()
    {
        (Width, Height) = (doc.Width, doc.Height);
        if (picked >= doc.Layers.Count || picked >= 0 && !doc.Layers[picked].Free) picked = -1;
        InvalidateVisual();
        Changed?.Invoke();
    }

    public bool IsTyping => entry != null;
    public Mark? Picked => picked >= 0 ? moving ?? doc.Layers[picked].Mark : null;

    // ---- Picture -----------------------------------------------------------------------------------------------

    public bool HitTest(Avalonia.Point point) => new Avalonia.Rect(Bounds.Size).Contains(point);

    public override void Render(Avalonia.Media.DrawingContext context)
    {
        using var dc = new DrawingContext(context);
        // All of them at once, because a pixelated or blurred area shows something of what lies below it.
        var layers = new List<Layer>();
        for (int i = 0; i < doc.Layers.Count; i++)
            if (i != retyping) layers.Add(i == picked && moving != null ? doc.Layers[i] with { Mark = moving } : doc.Layers[i]);
        if (drawing != null && (!drawing.IsSpanned || drawing.Points.Count >= 2)) layers.Add(new Layer("", null, drawing));
        if (working != null)
        {
            var pixels = working;
            if (workingLayer < 0) layers.Add(new Layer("", pixels));
            else layers[workingLayer] = layers[workingLayer] with { Image = pixels, Mark = null };
        }
        bool cut = false;
        for (int i = 0; i < layers.Count; i++)
        {
            if (!cut && layers[i].Image == null && Area != null) { dc.PushClip(Area); cut = true; }
            if (layers[i].Visible) PaintDocument.Draw(dc, doc.Area, layers, i);
        }
        if (cut) dc.Pop();
        Over?.Invoke(dc);
        DrawAids(dc);
        if (Selection != null) dc.DrawGeometry(null, new Pen(Brushes.White, Px) { DashStyle = new DashStyle([3,3],0) }, Selection);
        if (entry == null) Picked?.DrawHandles(dc, Px);
        if (preview is { } p && PreviewDiameter > 0 && (Area == null || Area.FillContains(p)))
        {
            double r = PreviewDiameter / 2;
            dc.DrawEllipse(null, new Pen(Brushes.Black, 3 * Px), p, r, r);
            dc.DrawEllipse(null, new Pen(Brushes.White, Px), p, r, r);
        }
    }

    void DrawAids(DrawingContext dc)
    {
        if (Aids == Aids.None) return;
        var cyan = new Pen(new SolidColorBrush(Color.FromRgb(0, 176, 255)), Px);
        void DrawGuide(Guide g)
        {
            if (g.Vertical) dc.DrawLine(cyan, new(g.At,0), new(g.At,Height));
            else dc.DrawLine(cyan, new(0,g.At), new(Width,g.At));
        }
        if (Aids.HasFlag(Aids.Guides)) foreach (var g in doc.Guides) DrawGuide(g);
        if (newGuide != null) DrawGuide(newGuide);
        foreach (var line in alignment) dc.DrawLine(cyan, line.From, line.To);
        if (!Aids.HasFlag(Aids.Rulers)) return;
        double span = 16 * Px, step = 10;
        while (step < 8 * Px) step *= 2;
        var bg = new SolidColorBrush(Color.FromArgb(210,32,32,34));
        dc.DrawRectangle(bg, null, new Rect(0,0,Width,span));
        dc.DrawRectangle(bg, null, new Rect(0,span,span,Math.Max(0,Height-span)));
        var pen = new Pen(Brushes.White, Px);
        for (int i = 1; i * step < Math.Max(Width,Height); i++)
        {
            double x = i * step, start = (i % 5 == 0 ? 4 : 11) * Px;
            if (x < Width) dc.DrawLine(pen, new(x,start), new(x,span));
            if (x < Height) dc.DrawLine(pen, new(start,x), new(span,x));
        }
    }

    Snapper Snapper()
    {
        double[] Stops(bool vertical, double length) => [
            .. Aids.HasFlag(Aids.SnapToPicture) ? new[] { 0, length/2, length } : [],
            .. Aids.HasFlag(Aids.Guides | Aids.SnapToGuides) ? doc.Guides.Where(g => g.Vertical == vertical).Select(g => g.At) : []];
        var boxes = Aids.HasFlag(Aids.SnapToObjects) ? doc.Layers.Where((l,i) => i != picked && l.Visible && l.Mark != null).Select(l => l.Mark!.Bounds) : [];
        return new Snapper([..boxes], Stops(true,Width), Stops(false,Height), doc.Area.Size, 6 * Px);
    }

    // ---- Mouse -------------------------------------------------------------------------------------------------

    /// <summary>The pixel under the pointer.</summary>
    public Point PixelAt(PointerEventArgs e) => e.GetPosition(this) is var p ? new(Math.Clamp(Math.Floor(p.X), 0, doc.Width - 1), Math.Clamp(Math.Floor(p.Y), 0, doc.Height - 1)) : default;

    int LayerAt(Func<Mark, bool> wanted)
    {
        for (int i = doc.Layers.Count - 1; i >= 0; i--) if (doc.Layers[i] is { Free: true, Mark: { } mark } && wanted(mark)) return i;
        return -1;
    }

    public bool IsOnGrip(Point p) => Picked?.HandleAt(p, Px) >= 0;
    double Reach => 3.5 * Px;

    /// <summary>Mouse button pressed at a pixel. False when there is nothing to do.</summary>
    public bool Press(Point p, int clicks = 1)
    {
        from = p;
        if (Tool == null && Aids.HasFlag(Aids.Rulers | Aids.Guides) && Math.Min(p.X,p.Y) < 16*Px)
        {
            drag = Drag.Guide;
            newGuide = p.X < 16*Px ? new(true,p.X) : new(false,p.Y);
            return true;
        }
        if (Picked is { } mark && (handle = mark.HandleAt(p, Px)) >= 0) { drag = handle == Box.Knob ? Drag.Turn : Drag.Resize; return true; }

        int hit = GrabAt(p);
        if (hit >= 0)
        {
            Pick(hit);
            if (doc.Layers[hit].Mark is { } found && clicks > 1 && (found.IsText || found.IsNumber)) Retype(hit);
            else drag = Drag.Move;
            return true;
        }
        Unpick();
        switch (Tool)
        {
            case null: return false;
            case SnipPro.Tool.Select or SnipPro.Tool.Lasso:
                drag = Drag.Marquee;
                lasso = Tool is SnipPro.Tool.Lasso ? [p] : null;
                UpdateSelection(p);
                break;
            case SnipPro.Tool.Eraser or SnipPro.Tool.Airbrush: return StartRub(p);
            case SnipPro.Tool.Fill:
                doc.Fill(p + new Vector(.5,.5), Color, 0);
                return false;
            case SnipPro.Tool.Picker:
                Sample(p);
                return false;
            case Cover cover:
                drawing = Mark.Redaction(cover, p);
                drag = Drag.Draw;
                break;
            case SnipPro.Tool.Text:
                entry = new TextEntry(paper, new Mark { Tool = SnipPro.Tool.Text, Color = Color, Font = TextLook, Points = [p] }, typed =>
                {
                    entry = null;
                    if (typed != null) Add(typed, pick: true);
                    EndTyping();
                });
                drag = Drag.TextWidth;
                break;
            case SnipPro.Tool.Number:
                Add(Mark.Dot(Numbers.Take(doc.Marks), p, (22 + Thickness * 2) * Density, Color, 1, Numbers.Series), pick: true);
                drag = Drag.Move;
                break;
            default:
                drag = Drag.Draw;
                drawing = new Mark { Tool = Tool as Tool? ?? SnipPro.Tool.Shape, Shape = Tool as ShapeKind? ?? default, Color = Color, Points = [p], Size = PenSize(Tool is SnipPro.Tool.Highlighter) };
                if (drawing.Tool == SnipPro.Tool.Shape)
                {
                    drawing.Points.Add(p);
                    drawing.Fill = Filled ? Secondary : null;
                    drawing.Outline = Outline || !Filled;
                }
                break;
        }
        return true;
    }

    /// <summary>The layer that a press takes hold of, or -1. Without a tool everything can be grabbed. Tools for text and dots grab their own kind, and shapes the picked one, so they can also be drawn over others.</summary>
    int GrabAt(Point p) => Tool is ShapeKind ? Picked?.Hit(p, Reach) == true ? picked : -1
        : LayerAt(m => Tool switch { null => m.Hit(p, Reach), SnipPro.Tool.Text => m.IsText && m.Hit(p, 0), SnipPro.Tool.Number => m.IsNumber && m.Hit(p, 0), _ => false });

    double PenSize(bool highlighter) => (highlighter ? Thickness * 4 + 6 : Thickness) * Density;
    TextStyle TextLook => new(Family, FontSizeOverride ?? (12 + Thickness * 3) * Density, Bold, Italic, Underline);

    /// <summary>Mouse moved with the button held.</summary>
    /// <param name="free">Turning does not halt anywhere.</param>
    public void MoveTo(Point p, bool shift = false, bool free = false)
    {
        var mark = picked >= 0 ? doc.Layers[picked].Mark! : null;
        switch (drag)
        {
            case Drag.Marquee: UpdateSelection(p); break;
            case Drag.Rub: Rub(p); break;
            // A shaky click must not shift anything.
            case Drag.Guide: newGuide = newGuide! with { At = newGuide!.Vertical ? p.X : p.Y }; break;
            case Drag.Move:
                if (moving == null && (p - from).Length < 3 * Px) break;
                moving = mark!.Moved(p - from);
                alignment = [];
                if (!free && Aids != Aids.None)
                {
                    (var by, alignment) = Snapper().Move(moving.Bounds);
                    moving = moving.Moved(by);
                }
                break;
            case Drag.Resize:
                var delta = p - from;
                alignment = [];
                if (!free && Aids != Aids.None && !mark!.HasPointHandles && mark.Angle == 0 && handle < Box.Grips.Length)
                    (delta, alignment) = Snapper().Resize(mark.Bounds, handle, delta, mark.KeepsRatio(shift));
                moving = mark!.DragHandle(handle, delta, shift);
                break;
            case Drag.Turn: moving = mark!.TurnedByKnob(from, p, shift, free); break;
            // A click makes a text as wide as what is typed, a drag sets the width.
            case Drag.TextWidth: if (p.X - from.X > 20 * Px) entry?.Change(m => m.Wrap = p.X - from.X); break;
            case Drag.Draw when drawing!.Shape == ShapeKind.Polygon && drawing.Tool == SnipPro.Tool.Shape:
                if ((drawing.Points[^1] - p).Length >= 4 * Px) drawing.Points.Add(p);
                break;
            case Drag.Draw when drawing!.IsSpanned: drawing.Points = [drawing.Points[0], shift ? Mark.Constrain(drawing.Points[0], p, drawing.Shape) : p]; break;
            // Shift keeps freehand strokes straight.
            case Drag.Draw when shift: drawing!.Points = [drawing.Points[0], Mark.Constrain(drawing.Points[0], p, ShapeKind.Line)]; break;
            case Drag.Draw: drawing!.Points.Add(p); break;
        }
        InvalidateVisual();
    }

    /// <summary>Mouse button released.</summary>
    public void Release()
    {
        var was = drag;
        drag = Drag.None;
        if (was == Drag.Rub) FinishRub();
        if (was == Drag.Marquee && lasso is { Count: < 3 }) ClearSelection();
        alignment = [];
        if (newGuide is { } guide)
        {
            newGuide = null;
            if (guide.At >= 16 * Px) doc.SetGuides([..doc.Guides,guide]);
        }
        if (moving is { } moved)
        {
            moving = null;
            doc.Change(picked, moved.Settled());
        }
        // The text tool drags a text, and a click without a drag types in it.
        else if (was == Drag.Move && Tool is SnipPro.Tool.Text && picked >= 0) Retype(picked);
        if (drawing is { } drawn)
        {
            drawing = null;
            if (!drawn.IsSpanned) Add(drawn, pick: false);
            else if (drawn.Shape == ShapeKind.Polygon)
            {
                drawn.Points = drawn.Points.Distinct().ToList();
                if (drawn.Points.Count >= 3) Add(drawn, pick: true);
            }
            else if (drawn.Shape == ShapeKind.Curve && (drawn.Points[1]-drawn.Points[0]).Length >= 3*Px)
            {
                var v = drawn.Points[1] - drawn.Points[0];
                drawn.Points.Add(drawn.Points[0] + new Vector(v.X/2 + v.Y/4,v.Y/2 - v.X/4));
                Add(drawn, pick: true);
            }
            // It shows its grips at once, so it can be corrected without another tool.
            else if (drawn.Points.Count > 1 && (drawn.Points[1] - drawn.Points[0]).Length >= 3 * Px) Add(drawn, pick: true);
            // Just a click: nothing was drawn, but it can pick what is there.
            else if (LayerAt(m => m.Hit(from, Reach)) is >= 0 and var hit) Pick(hit);
        }
        InvalidateVisual();
    }

    public Cursor CursorAt(Point p)
    {
        if (Picked is { } mark && mark.HandleAt(p, Px) is >= 0 and var grip) return mark.HandleCursor(grip);
        if (Tool != null) return GrabAt(p) >= 0 ? Cursors.SizeAll : Tool is SnipPro.Tool.Text ? Cursors.IBeam : Cursors.Cross;
        return LayerAt(m => m.Hit(p, Reach)) >= 0 ? Cursors.Hand : Cursors.Arrow;
    }

    // ---- Elements ----------------------------------------------------------------------------------------------

    public void Add(Mark mark, bool pick)
    {
        doc.Add(mark);
        picked = -1;
        if (pick) Pick(doc.ActiveIndex);
        Changed?.Invoke();
    }

    /// <summary>Picks an element and shows its look in the toolbar.</summary>
    void Pick(int index)
    {
        picked = index;
        if (EditorMode) doc.ActiveIndex = index;
        var mark = doc.Layers[index].Mark!;
        Color = mark.Color;
        if (mark.Fill is { } color) Secondary = color;
        if (mark is { IsText: false, IsNumber: false, Image: null, Tool: not SnipPro.Tool.Highlighter }) Thickness = Math.Clamp(Math.Round(mark.Size / Density), 1, 40);
        InvalidateVisual();
        Changed?.Invoke();
    }

    public void SelectLayer(int index)
    {
        CommitText();
        Unpick();
        doc.ActiveIndex = index;
        if (doc.Layers[index].Free) Pick(index);
        else Changed?.Invoke();
    }

    /// <summary>False when nothing was picked. A key can do this while the mouse holds the element. The rest of that drag then does nothing.</summary>
    public bool Unpick()
    {
        bool was = picked >= 0;
        picked = -1;
        moving = null;
        if (drag is Drag.Move or Drag.Resize or Drag.Turn) drag = Drag.None;
        InvalidateVisual();
        return was;
    }

    void Retype(int index)
    {
        var mark = doc.Layers[index].Mark!;
        retyping = index;
        entry = new TextEntry(paper, TextEntry.StartOf(mark), typed =>
        {
            entry = null;
            retyping = -1;
            if (typed is { Text: "" }) { if (mark.IsText) Delete(); }
            else if (typed != null) doc.Change(index, mark.IsText ? typed : mark.With(m => m.Text = typed.Text.Trim()));
            EndTyping();
        });
        InvalidateVisual();
    }

    void EndTyping()
    {
        InvalidateVisual();
        Focus();
    }

    public void CommitText() => entry?.Commit();

    public void Delete()
    {
        if (Selection != null) { ClearPixels(); return; }
        if (picked < 0) return;
        doc.ActiveIndex = picked;
        Unpick();
        doc.DeleteLayer();
    }

    public void Undo() => Step(doc.Undo);
    public void Redo() => Step(doc.Redo);
    void Step(Action step)
    {
        CommitText();
        ResetGesture();
        Unpick();
        step();
    }

    /// <summary>Picks a tool; null goes back to picking and moving.</summary>
    public void SetTool(object? tool)
    {
        CommitText();
        ResetGesture();
        Tool = tool;
        Unpick();
        if (tool is SnipPro.Tool.Number) Numbers.Restart();
        InvalidateVisual();
        Changed?.Invoke();
        Focus();
    }

    /// <summary>Sets colour and thickness for new elements, and for the picked one or the text being typed.</summary>
    public void SetPen(Color color, double thickness)
    {
        bool resized = thickness != Thickness;
        (Color, Thickness) = (color, Math.Clamp(thickness, 1, 40));
        void Look(Mark m)
        {
            m.Color = color;
            if (!resized) return;
            if (m.IsText) m.Font = m.Font with { Size = TextLook.Size }; else if (!m.IsNumber && m.Image == null) m.Size = PenSize(m.Tool == SnipPro.Tool.Highlighter);
        }
        if (entry != null) { if (retyping < 0 || doc.Layers[retyping].Mark!.IsText) entry.Change(Look); }
        // Dragging the slider is one undo step.
        else if (picked >= 0) doc.Change(picked, doc.Layers[picked].Mark!.Edited(Look), resized ? $"thickness {picked}" : null);
        Changed?.Invoke();
    }
}

/// <summary>Text typed straight onto the picture.</summary>
sealed class TextEntry
{
    readonly Canvas host;
    readonly Mark first;
    readonly Action<Mark?> done;
    bool finished;

    public TextBox Input { get; }
    /// <summary>The text as it would be drawn right now.</summary>
    public Mark Mark { get; private set; }

    /// <param name="mark">The text to start with, with its place and look. It can be empty.</param>
    /// <param name="done">Gets the finished text, or null when typing was cancelled or changed nothing.</param>
    public TextEntry(Canvas host, Mark mark, Action<Mark?> done)
    {
        (this.host, this.done, first) = (host, done, mark);
        // Nobody can type upside down.
        Mark = mark.With(m => (m.Turns, m.Mirror) = (0, false));
        Input = new TextBox { Text = mark.Text, AcceptsReturn = true, MinWidth = 40, MinHeight = 0, Padding = default, BorderThickness = new(1), CornerRadius = default, TextAlignment = Avalonia.Media.TextAlignment.Left };
        // The theme would put its own colours behind the text while it has the focus.
        foreach (var state in new[] { "", "PointerOver", "Focused" })
        {
            Input.Resources["TextControlBackground" + state] = Avalonia.Media.Brushes.Transparent;
            Input.Resources["TextControlBorderBrush" + state] = Avalonia.Media.Brushes.DodgerBlue;
        }
        Input.Resources["TextControlBorderThemeThicknessFocused"] = new Avalonia.Thickness(1);
        Show();
        Input.TextChanged += (_, _) => Change(m => m.Text = Typed);
        Input.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape && !(e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta)) return;
            e.Handled = true;
            Finish(e.Key == Key.Enter);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Input.AttachedToVisualTree += (_, _) => { Input.Focus(); Input.SelectAll(); };
        host.Children.Add(Input);
    }

    /// <summary>What is typed when a mark is double-clicked: the text itself, or the label of a dot.</summary>
    public static Mark StartOf(Mark mark) => mark.IsText ? mark
        : new Mark { Tool = Tool.Text, Text = mark.Text, Color = mark.Color, Font = new TextStyle("Segoe UI", Math.Max(12, mark.Bounds.Height * 0.58), Bold: true), Points = [mark.Bounds.TopLeft] };

    string Typed => (Input.Text ?? "").Replace("\r\n", "\n");

    void Finish(bool keep)
    {
        if (finished) return;
        finished = true;
        host.Children.Remove(Input);
        var text = Mark.Edited(m => m.Text = Typed.TrimEnd()).With(m => (m.Turns, m.Mirror) = (first.Turns, first.Mirror));
        static object LookOf(Mark m) => (m.Text, m.Color, m.Font, m.Wrap, m.Angle, m.Points[0]);
        // A new text that stayed empty is nothing, also when its box was sized.
        done(keep && (text.Text != "" || first.Text != "") && !LookOf(text).Equals(LookOf(first)) ? text : null);
    }

    /// <summary>Accepts what was typed and closes the box.</summary>
    public void Commit() => Finish(true);

    /// <summary>Changes the look, the text or the width.</summary>
    public void Change(Action<Mark> change)
    {
        Mark = Mark.Edited(change);
        Show();
    }

    void Show()
    {
        var font = Mark.Font;
        Input.FontFamily = new FontFamily(font.Family).Native;
        Input.FontSize = font.Size;
        Input.FontWeight = font.Bold ? FontWeights.Bold : FontWeights.Normal;
        Input.FontStyle = font.Italic ? FontStyles.Italic : FontStyles.Normal;
        Input.Foreground = Input.CaretBrush = new SolidColorBrush(Mark.Color).Native;
        Input.FlowDirection = IsRightToLeft(Input.Text ?? "") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Input.TextWrapping = Mark.Wrap == null ? Avalonia.Media.TextWrapping.NoWrap : Avalonia.Media.TextWrapping.Wrap;
        // 1 is the border.
        Input.Width = Mark.Wrap + 2 ?? double.NaN;
        Canvas.SetLeft(Input, Mark.Corner.X - 1);
        Canvas.SetTop(Input, Mark.Corner.Y - 1);
        Input.RenderTransformOrigin = new(1, 1, Avalonia.RelativeUnit.Absolute);
        Input.RenderTransform = new Avalonia.Media.RotateTransform(Mark.Angle);
    }
}

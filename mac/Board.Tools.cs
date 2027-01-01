using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipPro;

sealed partial class Board
{
    WriteableBitmap? working;
    int workingLayer;
    Point last;
    List<Point>? lasso;
    Int32Rect region;
    public Geometry? Selection { get; private set; }
    public bool Filled, Bold, Italic, Underline;
    public bool Outline = true;
    public string Family = "Segoe UI";
    public Color Secondary { get; private set; } = Colors.White;
    public event Action? ScreenColorRequested;
    public void RequestScreenColor() => ScreenColorRequested?.Invoke();
    public void SetSecondary(Color color)
    {
        Secondary = color;
        if (Picked is { Tool: SnipPro.Tool.Shape, Fill: not null } mark)
            doc.Change(picked,mark.With(m => m.Fill = color));
        Changed?.Invoke();
    }
    public double? FontSizeOverride;

    public void FormatText(string family, double size, bool bold, bool italic, bool underline)
    {
        (Family, FontSizeOverride, Bold, Italic, Underline) = (family, size, bold, italic, underline);
        if (entry != null) entry.Change(m => m.Font = TextLook);
        else if (Picked is { IsText: true } text) doc.Change(picked, text.Edited(m => m.Font = TextLook));
        else SetTool(SnipPro.Tool.Text);
    }

    public void StyleShape(bool fill, bool outline)
    {
        Filled = fill;
        Outline = !fill || outline;
        if (Picked is { Tool: SnipPro.Tool.Shape } mark)
            doc.Change(picked, mark.Edited(m => { m.Fill = Filled ? Secondary : null; m.Outline = Outline; }));
    }

    void ResetGesture()
    {
        ClearSelection();
        working = null;
        drawing = moving = null;
        newGuide = null;
        alignment = [];
        drag = Drag.None;
    }

    public void ClearSelection()
    {
        Selection = null;
        lasso = null;
        InvalidateVisual();
    }

    public void SelectAll()
    {
        SetTool(SnipPro.Tool.Select);
        from = new(0,0);
        UpdateSelection(new(doc.Width-1,doc.Height-1));
    }

    void UpdateSelection(Point p)
    {
        if (lasso != null && lasso[^1] != p) lasso.Add(p);
        var box = lasso == null ? new Rect(from,p) : new Rect(
            new Point(lasso.Min(t => t.X),lasso.Min(t => t.Y)), new Point(lasso.Max(t => t.X),lasso.Max(t => t.Y)));
        region = new((int)box.Left,(int)box.Top,(int)box.Width+1,(int)box.Height+1);
        Selection = lasso is { Count: >= 3 }
            ? new PathGeometry([new PathFigure(lasso[0],[new PolyLineSegment(lasso.Skip(1),true)],true)])
            : new RectangleGeometry(new Rect(region.X,region.Y,region.Width,region.Height));
        InvalidateVisual();
    }

    public BitmapSource CopyPixels()
    {
        if (Selection == null) return doc.Flatten();
        return Imaging.Render(region.Width, region.Height, dc =>
        {
            dc.PushTransform(new TranslateTransform(-region.X,-region.Y));
            dc.PushClip(Selection);
            dc.DrawImage(doc.Flatten(),doc.Area);
        });
    }

    public bool CanClear => Selection != null && !doc.Active.Locked && doc.Active.Visible && doc.Active.Mark is not { IsCover: true };
    public void ClearPixels()
    {
        if (!CanClear) return;
        doc.Clear(doc.ActiveIndex,Selection!,Secondary);
        ClearSelection();
    }

    public void Crop(bool layerOnly)
    {
        if (Selection == null) return;
        if (layerOnly && CanClear) doc.Trim(doc.ActiveIndex, Selection);
        else if (!layerOnly) doc.Crop(region);
        ClearSelection();
    }

    public void TransformPicture(Action<PaintDocument> action)
    {
        CommitText();
        ResetGesture();
        Unpick();
        action(doc);
    }

    void Sample(Point p)
    {
        SetPen(SampleColor(doc.Flatten(),p),Thickness);
    }

    internal static Color SampleColor(BitmapSource source, Point p)
    {
        int value = Imaging.Pixels(Imaging.Crop(source,new Int32Rect((int)p.X,(int)p.Y,1,1)))[0];
        int a = (int)((uint)value >> 24);
        byte Component(int bits) => a == 0 ? (byte)0 : (byte)Math.Min(255, (((value >> bits) & 255)*255+a/2)/a);
        return Color.FromArgb((byte)a,Component(16),Component(8),Component(0));
    }

    bool StartRub(Point p)
    {
        last = p;
        workingLayer = -1;
        if (Tool is SnipPro.Tool.Eraser)
        {
            workingLayer = doc.ElementAt(p, PenSize(false)/2);
            if (workingLayer < 0) workingLayer = doc.PixelLayer;
            if (workingLayer < 0 || doc.Layers[workingLayer] is { Locked:true } or { Visible:false } or { Mark.IsCover:true }) return false;
            working = new WriteableBitmap(doc.PixelsOf(workingLayer));
        }
        else working = new WriteableBitmap(Imaging.Render(doc.Width,doc.Height,_ => {}));
        drag = Drag.Rub;
        Rub(p);
        InvalidateVisual();
        return true;
    }

    void Rub(Point p)
    {
        if (workingLayer >= 0) Imaging.Erase(working!,last,p,PenSize(false),Imaging.Premultiplied(doc.Behind(workingLayer,Secondary)));
        else Imaging.Spray(working!,p,PenSize(false),Color,1);
        last = p;
    }

    void FinishRub()
    {
        var pixels = working!;
        working = null;
        if (workingLayer >= 0) doc.SetPixels(workingLayer,pixels);
        else if (Imaging.Trim(pixels) is { } spray) Add(Mark.Picture(spray.Image,spray.At,SnipPro.Tool.Airbrush),false);
    }
}

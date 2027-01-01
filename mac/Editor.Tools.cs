using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace SnipPro;

sealed partial class Editor
{
    readonly ScrollViewer viewport = new();
    double zoom;

    void SetZoom(double value)
    {
        zoom = value == 0 ? 0 : Math.Clamp(value,.05,16);
        viewport.HorizontalScrollBarVisibility = viewport.VerticalScrollBarVisibility =
            zoom == 0 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        if (zoom == 0) view.Width = view.Height = double.NaN;
        Fit();
    }
    void ZoomBy(double multiplier) => SetZoom((zoom == 0 ? RenderScaling / board.Px : zoom) * multiplier);

    async void Cut()
    {
        if (!board.CanClear) return;
        var original = board.Doc;
        var area = board.Selection;
        var active = original.Active;
        await ImageActions.Copy(this,board.CopyPixels());
        if (board.Doc == original && original.Active == active && area == board.Selection) board.ClearPixels();
    }

    void AddPictureTools(StackPanel bar)
    {
        int at = bar.Children.Count-1;
        void Add(string icon, string label, Action click) => bar.Children.Insert(at++, Ui.Button(icon,T(label),click));
        bar.Children.Insert(at++,Ui.Divider());
        var image = new StackPanel { Spacing = 4, FlowDirection = Flow };
        var menu = new Flyout { Content = image };
        void Item(string label, Action run)
        {
            var button = Settings.ActionButton(label,() => { menu.Hide(); run(); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            image.Children.Add(button);
        }
        foreach (var (turn,name) in new[] { (Turn.Left,"Rotate left"),(Turn.Right,"Rotate right"),(Turn.FlipHorizontal,"Flip horizontally"),(Turn.FlipVertical,"Flip vertically") })
            Item(name, () => board.TransformPicture(doc => doc.Turn(turn)));
        Item("Crop only this layer to the selected area",() => board.Crop(true));
        Item("Remove all guides",() => board.TransformPicture(doc => doc.SetGuides([])));
        Item("Make permanent",() => board.TransformPicture(doc => { if (doc.HidesContent) doc.MakePermanent(); }));
        Add("crop","Crop the picture to the selection", () =>
        {
            if (board.Selection == null) board.SetTool(Tool.Select);
            else board.Crop(false);
        });
        Add("resize","Resize", ResizePicture);
        var rotate = Ui.Button("rotate", T("Rotate or flip"), () => {});
        rotate.Flyout = menu;
        bar.Children.Insert(at++,rotate);
        Add("minus","Zoom out",() => ZoomBy(.8));
        Add("zoom","Zoom in",() => ZoomBy(1.25));
        Add("screen","Fit to window",() => SetZoom(0));
        Add("pin","Pin to the screen",() => { board.CommitText(); PictureActions.Pin(board.CopyPixels()); });
        Add("text","Get text from picture",() => { board.CommitText(); PictureActions.Read(board.CopyPixels()); });
    }

    async void ResizePicture()
    {
        board.CommitText();
        var doc = board.Doc;
        var dialog = new Window { Title = T("Resize"), Width = 340, CanResize = false, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, FlowDirection = Flow };
        NumericUpDown Input(int n) => new() { Minimum = 1, Maximum = PaintDocument.MaxSide, Value = n, FormatString = "0", ClipValueToMinMax = true };
        var w = Input(doc.Width);
        var h = Input(doc.Height);
        var keep = new CheckBox { Content = T("Keep proportions"), IsChecked = true };
        bool syncing = false;
        void Pair(NumericUpDown source, NumericUpDown dest, decimal ratio)
        {
            if (syncing || keep.IsChecked != true || source.Value == null) return;
            syncing = true;
            dest.Value = Math.Clamp(Math.Round(source.Value.Value * ratio),1,PaintDocument.MaxSide);
            syncing = false;
        }
        w.ValueChanged += (_,_) => Pair(w,h,(decimal)doc.Height/doc.Width);
        h.ValueChanged += (_,_) => Pair(h,w,(decimal)doc.Width/doc.Height);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(Settings.ActionButton("Cancel",dialog.Close));
        row.Children.Add(Settings.ActionButton("OK",() =>
        {
            if (w.Value is not decimal width || h.Value is not decimal height) return;
            board.TransformPicture(d => d.Scale((int)Math.Round(width),(int)Math.Round(height)));
            dialog.Close();
        },true));
        dialog.Content = new StackPanel { Margin = new(22), Spacing = 8, Children =
        {
            new TextBlock { Text = T("_Width (px)").Replace("_","") }, w,
            new TextBlock { Text = T("_Height (px)").Replace("_","") }, h, keep, row
        } };
        await dialog.ShowDialog(this);
    }
}

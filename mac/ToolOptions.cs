using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipPro;

sealed partial class ToolBar
{
    readonly StackPanel extra = new();
    void AddColors()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var first = new Border { Width = 20, Height = 20, CornerRadius = new(10), BorderBrush = Brushes.Gray, BorderThickness = new(1) };
        var second = new Border { Width = 20, Height = 20, CornerRadius = new(10), BorderBrush = Brushes.Gray, BorderThickness = new(1) };
        void SyncColors()
        {
            first.Background = new SolidColorBrush(Board.Color);
            second.Background = new SolidColorBrush(board.Secondary);
        }
        board.Changed += SyncColors;
        SyncColors();
        row.Children.Add(Ui.Button(first,T("Color 1: left mouse button"),() => EditColor(first,false)));
        row.Children.Add(Ui.Button(second,T("Fill (Color 2)"),() => EditColor(second,true)));
        row.Children.Add(Ui.Button("dropper",T("Pick color from screen"),board.RequestScreenColor));
        palette.Children.Add(row);
    }

    void EditColor(Control anchor, bool secondary)
    {
        var color = secondary ? board.Secondary : Board.Color;
        var popup = new Flyout();
        var body = new StackPanel { Width = 200, Spacing = 4, FlowDirection = Flow };
        var sample = new Border { Height = 32, CornerRadius = new(8), Background = new SolidColorBrush(color) };
        var hex = new TextBox { Text = color.ToString(), MaxLength = 9, FlowDirection = FlowDirection.LeftToRight };
        body.Children.AddRange([sample,hex]);
        var channels = new List<Slider>();
        bool busy = false;
        foreach (var (name,level) in new[] { ("Red",color.R), ("Green",color.G), ("Blue",color.B), ("Opacity",color.A) })
        {
            var s = new Slider { Minimum = 0, Maximum = 255, Value = level, TickFrequency = 1, IsSnapToTickEnabled = true };
            body.Children.AddRange([new TextBlock { Text = T(name) },s]);
            channels.Add(s);
        }
        var ok = Settings.ActionButton("OK",() =>
        {
            popup.Hide();
            if (secondary) board.SetSecondary(color); else board.SetPen(color,Board.Thickness);
        },true);
        foreach (var s in channels) s.ValueChanged += (_,_) =>
        {
            if (busy) return;
            color = System.Windows.Media.Color.FromArgb((byte)channels[3].Value,(byte)channels[0].Value,(byte)channels[1].Value,(byte)channels[2].Value);
            hex.Text = color.ToString();
            sample.Background = new SolidColorBrush(color);
            ok.IsEnabled = true;
        };
        hex.TextChanged += (_,_) =>
        {
            if (!Color.TryParse(hex.Text ?? "",out var parsed)) { ok.IsEnabled = false; return; }
            busy = true;
            color = System.Windows.Media.Color.FromArgb(parsed.A,parsed.R,parsed.G,parsed.B);
            (channels[0].Value,channels[1].Value,channels[2].Value,channels[3].Value) = (parsed.R,parsed.G,parsed.B,parsed.A);
            sample.Background = new SolidColorBrush(parsed);
            ok.IsEnabled = true;
            busy = false;
        };
        body.Children.Add(ok);
        popup.Content = body;
        popup.ShowAt(anchor);
    }
    StackPanel MoreTools()
    {
        foreach (var (tool,icon,label) in new (Tool,string,string)[]
        {
            (Tool.Select,"select","Select an area"), (Tool.Lasso,"free","Select a freeform area"),
            (Tool.Pencil,"pencil","Pencil: sharp pixels"), (Tool.Calligraphy,"nib","Calligraphy pen"),
            (Tool.Airbrush,"spray","Airbrush"), (Tool.Eraser,"eraser",Tip("Eraser ({0}). Erased text and shapes can still be moved, but not retyped or restyled","E")),
            (Tool.Fill,"fill","Fill"), (Tool.Picker,"dropper","Color picker")
        }) extra.Children.Add(Ui.Toggle<ToggleButton>(icon,T(label),tool,board.SetTool));

        var gallery = new WrapPanel { Width = 228 };
        var shapes = new Flyout { Content = gallery };
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            var path = new Avalonia.Controls.Shapes.Path { Data = Shapes.Icon(kind).Native, Width = 18, Height = 18, StrokeThickness = 1.5, Stretch = Stretch.Uniform };
            path[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = path[!Avalonia.Controls.Documents.TextElement.ForegroundProperty];
            gallery.Children.Add(Ui.Button(path, T(Shapes.Name(kind)), () => { shapes.Hide(); board.SetTool(kind); }));
        }
        var outline = new CheckBox { Content = T("Outline"), IsChecked = true };
        var fill = new CheckBox { Content = T("Fill") };
        void Style()
        {
            if (fill.IsChecked != true) outline.IsChecked = true;
            board.StyleShape(fill.IsChecked == true, outline.IsChecked == true);
        }
        outline.Click += (_,_) => Style();
        fill.Click += (_,_) => Style();
        gallery.Children.AddRange([outline,fill]);
        extra.Children.Add(FlyoutButton("shapes", "Shapes", shapes));
        var hides = new StackPanel { Width = 220, Spacing = 6, FlowDirection = Flow };
        var redact = new Flyout { Content = hides };
        foreach (var kind in Enum.GetValues<Cover>())
            hides.Children.Add(Settings.ActionButton(kind == Cover.Solid ? "Solid color" : kind.ToString(), () => { redact.Hide(); board.SetTool(kind); }));
        hides.Children.Add(new TextBlock { Text = T("Solid is the safe choice. Text that is pixelated or blurred can sometimes be recovered."), TextWrapping = TextWrapping.Wrap });
        extra.Children.Add(FlyoutButton("cover","Redact",redact));
        extra.Children.Add(Ui.Button("type",T("Font"), () => FontOptions(extra.Children.Last())));
        return extra;
    }

    static Button FlyoutButton(string icon, string label, Flyout flyout)
    {
        var b = Ui.Button(icon,T(label), () => {});
        b.Flyout = flyout;
        return b;
    }

    void FontOptions(Control anchor)
    {
        var look = board.Picked is { IsText:true } mark ? mark.Font : new TextStyle(board.Family, board.FontSizeOverride ?? (12 + Board.Thickness * 3)*board.Density, board.Bold,board.Italic,board.Underline);
        var names = FontManager.Current.SystemFonts.Select(f => f.Name).Prepend(look.Family).Distinct().ToArray();
        var family = new ComboBox { ItemsSource = names, SelectedIndex = 0, Width = 208 };
        var size = new NumericUpDown { Minimum = 1, Maximum = 2048, Value = (decimal)Math.Clamp(look.Size,1,2048) };
        var bold = new CheckBox { Content = T("Bold"), IsChecked = look.Bold };
        var italic = new CheckBox { Content = T("Italic"), IsChecked = look.Italic };
        var underline = new CheckBox { Content = T("Underline"), IsChecked = look.Underline };
        var popup = new Flyout();
        popup.Content = new StackPanel { Spacing = 6, FlowDirection = Flow, Children =
        {
            new TextBlock { Text = T("Font") }, family, new TextBlock { Text = T("Size") }, size, bold, italic, underline,
            Settings.ActionButton("OK", () =>
            {
                if (size.Value is not decimal n || family.SelectedItem is not string name) return;
                popup.Hide();
                board.FormatText(name,(double)n,bold.IsChecked == true,italic.IsChecked == true,underline.IsChecked == true);
            },true)
        } };
        popup.ShowAt(anchor);
    }
}

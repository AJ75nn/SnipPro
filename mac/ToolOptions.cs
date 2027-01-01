using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipPro;

sealed partial class ToolBar
{
    readonly StackPanel extra = new();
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

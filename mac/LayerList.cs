using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipPro;

sealed class LayerList : Border
{
    readonly Board board;
    readonly StackPanel rows = new() { Spacing = 4 };
    readonly Slider opacity = new() { Minimum = 0, Maximum = 100 };
    bool syncing;
    readonly StackPanel arrange = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel values = new() { Orientation = Orientation.Horizontal };
    public LayerList(Board board)
    {
        this.board = board;
        Width = 268; Margin = new(4); FlowDirection = Flow;
        string[] icons = ["Left","Center","Right","Top","Middle","Bottom","SpreadX","SpreadY"];
        string[] tips = ["Align left","Align centers","Align right","Align top","Align middles","Align bottom","Distribute horizontally","Distribute vertically"];
        for (int i=0; i<icons.Length; i++)
        {
            int action = i;
            var align = Ui.Button(icons[i]+"Lines",T(tips[i]),() =>
            {
                if (action < 6) board.Align((Side)action);
                else board.Distribute(action == 7);
            });
            align.Width = align.Height = 26;
            arrange.Children.Add(align);
        }
        foreach (string axis in new[] { "X","Y","W","H" })
        {
            var input = new TextBox { MinWidth = 0, Width = 54, FontSize = 12, Margin = new(1), Padding = new(4), PlaceholderText = axis };
            ToolTip.SetTip(input,axis);
            input.KeyDown += (_,e) =>
            {
                if (e.Key != Avalonia.Input.Key.Enter) return;
                e.Handled = true;
                if (double.TryParse(input.Text,out double n) && Math.Abs(n) <= PaintDocument.MaxSide)
                    board.Place(axis == "X" ? n : null, axis == "Y" ? n : null,axis == "W" ? n : null,axis == "H" ? n : null);
                board.Focus();
                Refresh();
            };
            values.Children.Add(new StackPanel { Children =
            {
                new TextBlock { Text = axis, FontSize = 11, Opacity = .75, HorizontalAlignment = HorizontalAlignment.Center }, input
            } });
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        void Add(string icon, string label, Action<PaintDocument> run) =>
            buttons.Children.Add(Ui.Button(icon,T(label), () =>
            {
                board.CommitText(); board.Unpick();
                run(board.Doc);
                Refresh();
            }));
        Add("add","New layer",doc => doc.AddLayer());
        Add("copy","Duplicate layer",doc => doc.DuplicateLayer());
        Add("up","Move layer up",doc => doc.MoveLayer(1));
        Add("down","Move layer down",doc => doc.MoveLayer(-1));
        Add("bin","Delete layer",doc => doc.DeleteLayer());
        var first = buttons;
        var more = new StackPanel { Orientation = Orientation.Horizontal };
        buttons = more;
        Add("layers","Group layers",doc => doc.Group());
        Add("shapes","Ungroup",doc => doc.Ungroup());
        Add("down","Merge the picked layers, or a single one with the layer below. Merged layers can no longer be edited separately",doc => doc.MergeDown());
        Add("screen","Merge all layers",doc => doc.MergeAll());
        more.Children.Add(Ui.Button("pencil",T("Rename"),Rename));
        opacity.ValueChanged += (_,e) => { if (!syncing) board.Doc.SetOpacity(e.NewValue / 100); };
        var top = new StackPanel { Children =
        {
            new TextBlock { Text = T("Arrange"), FontWeight = FontWeight.SemiBold, FontSize = 16 },
            arrange,values,
            new TextBlock { Text = T("Layers"), FontWeight = FontWeight.SemiBold, FontSize = 16, Margin = new(0,12,0,2) }
        } };
        DockPanel.SetDock(top,Dock.Top);
        var bottom = new StackPanel { Children = { new TextBlock { Text = T("Layer opacity") }, opacity,first,more } };
        DockPanel.SetDock(bottom,Dock.Bottom);
        Child = Settings.Panel(new DockPanel { Children = { top,bottom, new ScrollViewer { Content = rows } } });
        board.Changed += Refresh;
        PropertyChanged += (_,e) => { if (e.Property == IsVisibleProperty) Refresh(); };
    }

    async void Rename()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var doc = board.Doc;
        int at = doc.ActiveIndex;
        var name = new TextBox { Text = doc.Active.Name, MaxLength = 128 };
        var prompt = new Window { Width = 320, Title = T("Rename"), SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var save = Settings.ActionButton("OK", () => { if (!string.IsNullOrWhiteSpace(name.Text)) prompt.Close(name.Text.Trim()); },true);
        save.IsDefault = true;
        prompt.Content = new StackPanel { Margin = new(16), Spacing = 12, Children = { name,save } };
        if (await prompt.ShowDialog<string?>(owner) is { } text) doc.Rename(at,text);
    }

    void Refresh()
    {
        if (!IsVisible || syncing) return;
        syncing = true;
        try
        {
            var doc = board.Doc;
            var bounds = board.SelectionBox;
            arrange.IsEnabled = values.IsEnabled = !bounds.IsEmpty;
            arrange.Children[6].IsEnabled = arrange.Children[7].IsEnabled = board.CanDistribute;
            double[] numbers = [bounds.X,bounds.Y,bounds.Width,bounds.Height];
            for (int i=0; i<4; i++) ((TextBox)((StackPanel)values.Children[i]).Children[1]).Text = bounds.IsEmpty ? "" : numbers[i].ToString("0.#");
            opacity.Value = doc.Active.Opacity * 100;
            rows.Children.Clear();
            for (int i = doc.Layers.Count-1; i >= 0; i--)
            {
                int at = i;
                var layer = doc.Layers[i];
                var check = new CheckBox { IsChecked = layer.Visible };
                ToolTip.SetTip(check,T("Show or hide layer"));
                check.Click += (_,_) => { board.Unpick(); doc.SetVisible(at, !layer.Visible); };
                var padlock = Ui.Button("lock",T(layer.Locked ? "Unlock" : "Lock"), () => { board.Unpick(); doc.SetLocked([at],!layer.Locked); });
                padlock.Opacity = layer.Locked ? 1 : .4;
                DockPanel.SetDock(check,Dock.Left);
                DockPanel.SetDock(padlock,Dock.Right);
                var choose = Settings.ActionButton(layer.Name, () =>
                {
                    board.SelectLayer(at);
                }, doc.Selection.Contains(at));
                var name = new TextBlock { Text = layer.Group == null ? layer.Name : $"{layer.Group} / {layer.Name}", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                if (layer.Image != null && doc.CoverCount == 0)
                {
                    var thumb = new Image { Source = layer.Image.Native, Width = 28, Height = 22, Margin = new(0,0,6,0) };
                    DockPanel.SetDock(thumb,Dock.Left);
                    choose.Content = new DockPanel { Children = { thumb,name } };
                }
                else choose.Content = name;
                choose.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_,e) =>
                {
                    if (!e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Meta) && !e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift)) return;
                    e.Handled = true;
                    board.CommitText();
                    board.Unpick();
                    var selected = doc.Selection.ToHashSet();
                    if (!selected.Add(at)) selected.Remove(at);
                    doc.Select(selected);
                    Refresh();
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                choose.HorizontalAlignment = HorizontalAlignment.Stretch;
                choose.Padding = new(6);
                ToolTip.SetTip(choose,layer.Name);
                rows.Children.Add(new DockPanel { Children = { check,padlock,choose } });
            }
        }
        finally { syncing = false; }
    }
}

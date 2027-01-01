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
    public LayerList(Board board)
    {
        this.board = board;
        Width = 238; Margin = new(4); FlowDirection = Flow;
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
        opacity.ValueChanged += (_,e) => { if (!syncing) board.Doc.SetOpacity(e.NewValue / 100); };
        var top = new StackPanel { Children =
        {
            new TextBlock { Text = T("Layers"), FontWeight = FontWeight.SemiBold, FontSize = 16 },
            buttons, new TextBlock { Text = T("Opacity") }, opacity
        } };
        DockPanel.SetDock(top,Dock.Top);
        Child = Settings.Panel(new DockPanel { Children = { top, new ScrollViewer { Content = rows } } });
        board.Changed += Refresh;
        PropertyChanged += (_,e) => { if (e.Property == IsVisibleProperty) Refresh(); };
    }

    void Refresh()
    {
        if (!IsVisible || syncing) return;
        syncing = true;
        try
        {
            var doc = board.Doc;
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
                var choose = Settings.ActionButton(layer.Name, () => board.SelectLayer(at), i == doc.ActiveIndex);
                choose.Content = new TextBlock { Text = layer.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                choose.HorizontalAlignment = HorizontalAlignment.Stretch;
                choose.Padding = new(6);
                ToolTip.SetTip(choose,layer.Name);
                rows.Children.Add(new DockPanel { Children = { check,padlock,choose } });
            }
        }
        finally { syncing = false; }
    }
}

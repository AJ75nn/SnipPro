using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace SnipPro;

sealed partial class Settings : Window
{
    internal static readonly string[] Sections = ["General", "Shortcuts", "Snips", "Cards", "Videos", "Rulers, guides and snapping"];
    internal readonly StackPanel[] Pages = Sections.Select(name => new StackPanel
    {
        Spacing = 12, Children = { new TextBlock { Text = T(name), FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap } }
    }).ToArray();
    readonly StackPanel nav = new() { Spacing = 4 };
    readonly ScrollViewer scroll = new();
    readonly List<Button> buttons = [];
    static readonly IBrush violet = new SolidColorBrush(0xff5451d6);
    internal static Button ActionButton(string name, Action run, bool primary = false)
    {
        var b = new Button { Content = T(name), CornerRadius = new(20), Padding = new(18, 9), HorizontalContentAlignment = HorizontalAlignment.Center };
        if (primary) { b.Background = violet; b.Foreground = Brushes.White; }
        b.Click += (_, _) => run();
        return b;
    }
    static TextBlock Note(string label) => new() { Text = T(label), TextWrapping = TextWrapping.Wrap, Opacity = .8 };
    static CheckBox Check(StackPanel page, string label, bool value)
    {
        var c = new CheckBox { Content = new TextBlock { Text = T(label), TextWrapping = TextWrapping.Wrap }, IsChecked = value };
        page.Children.Add(c);
        return c;
    }
    internal void ShowPage(int index)
    {
        scroll.Content = Pages[index];
        scroll.Offset = default;
        for (int i = 0; i < buttons.Count; i++)
        {
            buttons[i].Background = i == index ? violet : Brushes.Transparent;
            buttons[i].Foreground = i == index ? Brushes.White : Foreground;
        }
    }
    internal static Border Panel(Control body) => new()
    {
        CornerRadius = new(20), Background = new SolidColorBrush(0x12808080), BorderBrush = new SolidColorBrush(0x32808080),
        BorderThickness = new(1), Padding = new(20,16), Child = body
    };

    public Settings(Action<Preferences> apply, int index = 0)
    {
        Title = T("Settings");
        Width = 860; Height = 568; MinWidth = 640; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = Flow;
        var p = Preferences.Current;
        for (int i = 0; i < Sections.Length; i++)
        {
            int at = i;
            var item = ActionButton(Sections[i], () => ShowPage(at));
            item.Content = new TextBlock { Text = T(Sections[i]), TextWrapping = TextWrapping.Wrap };
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            buttons.Add(item);
            nav.Children.Add(item);
        }
        var lang = new ComboBox
        {
            ItemsSource = Preferences.Languages.Select(code => code == "" ? "macOS" : CultureInfo.GetCultureInfo(code).NativeName).ToArray(),
            SelectedIndex = Array.IndexOf(Preferences.Languages, p.Language), MinWidth = 200
        };
        Pages[0].Children.AddRange([Note("Language"), lang]);
        var reduce = Check(Pages[0], "Reduce motion", p.ReduceMotion);
        Pages[0].Children.Add(Note(Lang.Code == "fa" ? "برای دیدن زبان جدید، پنجره‌های باز را ببندید و دوباره باز کنید." : "Reopen existing windows to see language changes."));
        Pages[0].Children.Add(Note(Lang.Code == "fa" ? "برای اجرای خودکار، SnipPro را در Login Items اضافه کنید. برای باز کردن پروژه با دوبار کلیک، در Finder از Get Info و Open With استفاده کنید." :
            "Add SnipPro to Login Items to launch at sign-in. To open projects by double-click, choose SnipPro in Finder under Get Info and Open With."));
        if (OperatingSystem.IsMacOS()) Pages[0].Children.Add(ActionButton("Open System Settings",() =>
            System.Diagnostics.Process.Start("/usr/bin/open",["x-apple.systempreferences:com.apple.LoginItems-Settings.extension"])));
        var keys = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(c => c.ToString()).ToArray();
        var key = new ComboBox { ItemsSource = keys, SelectedItem = p.Key, Width = 80 };
        Pages[1].Children.Add(Note("New snip"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var ctrl = Check(row, "⌃", p.Control);
        var option = Check(row, "⌥", p.Option);
        var shift = Check(row, "⇧", p.Shift);
        row.Children.AddRange([new TextBlock { Text = "⌘", VerticalAlignment = VerticalAlignment.Center }, key]);
        Pages[1].Children.Add(row);
        var other = new List<ComboBox>();
        foreach (string action in Preferences.Actions)
        {
            var box = new ComboBox { ItemsSource = new[] { T("No shortcut") }.Concat(keys.Select(k => "⇧⌘"+k)).ToArray(),
                SelectedIndex = Array.IndexOf(keys,p.OtherKeys[other.Count].ToString())+1, Width = 160, FlowDirection = FlowDirection.LeftToRight };
            other.Add(box);
            DockPanel.SetDock(box,Dock.Right);
            Pages[1].Children.Add(new DockPanel { Children = { box,Note(action) } });
        }

        var zoom = Check(Pages[2], "Show the selection magnifier", p.Magnifier);
        var pointer = Check(Pages[2], "Show the mouse pointer in snips", p.Pointer);
        Pages[2].Children.Add(Note("It is an element of its own, so the editor can move or delete it."));
        var copies = Check(Pages[2], "Also save each copied snip as a picture", p.Copies != null);
        string? folder = p.Copies;
        var path = Note(folder ?? "");
        var choose = ActionButton("Change folder…", async () =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } name) path.Text = folder = name;
        });
        void UpdateFolder() => choose.IsVisible = path.IsVisible = copies.IsChecked == true;
        copies.IsCheckedChanged += (_, _) => UpdateFolder();
        UpdateFolder();
        Pages[2].Children.AddRange([path, choose]);
        var history = Check(Pages[2], "Keep past snips", p.History);
        Pages[2].Children.Add(Note("They stay on this computer for 30 days, with your drawings still editable. What you covered with the redact tool is not kept. The tray menu shows them."));
        bool forget = false;
        var clear = ActionButton("Delete all past snips", async () =>
        {
            forget = await Message.Ask(this, T("Delete all past snips? This can't be undone."), T("Delete"), T("Cancel")) == 0;
            if (forget) Pages[2].Children.Last().IsEnabled = false;
        });
        clear.IsVisible = History.Files.Any();
        Pages[2].Children.Add(clear);
        var cards = Check(Pages[3], "Show a card after each snip", p.Cards);
        Pages[3].Children.Add(Note(Lang.Code == "fa" ? "برای کپی، ذخیره یا ویرایش، نشانگر را روی کارت نگه دارید. کارت پس از ۶ ثانیه بسته می‌شود." : "Point at the card to keep it open for copying, saving or editing. It closes after six seconds."));
        Func<Preferences, Preferences> video = VideoPage(Pages[4],p);
        var aids = new Dictionary<Aids, CheckBox>();
        foreach (var (flag, label) in new[] { (Aids.Rulers, "Rulers"), (Aids.Guides, "Guides"), (Aids.SnapToObjects, "Snap to other elements"), (Aids.SnapToGuides, "Snap to guides"), (Aids.SnapToPicture, "Snap to picture edges") })
            aids[flag] = Check(Pages[5], label, p.Aids.HasFlag(flag));

        async void Save()
        {
            if (ctrl.IsChecked != true && shift.IsChecked != true && option.IsChecked != true)
            {
                ShowPage(1);
                await Message.Ask(this, "⌘ + (⇧ / ⌥ / ⌃) + A–Z / 0–9", T("OK"));
                return;
            }
            if (copies.IsChecked == true && !Directory.Exists(folder))
            {
                ShowPage(2);
                await Message.Ask(this, T("Change folder…"), T("OK"));
                return;
            }
            try
            {
                apply(video(Preferences.Current with
                {
                    Language = Preferences.Languages[lang.SelectedIndex], ReduceMotion = reduce.IsChecked == true,
                    Key = (string)key.SelectedItem!, Control = ctrl.IsChecked == true, Option = option.IsChecked == true, Shift = shift.IsChecked == true,
                    OtherKeys = string.Concat(other.Select(b => b.SelectedIndex <= 0 ? "-" : keys[b.SelectedIndex-1])),
                    Magnifier = zoom.IsChecked == true, Pointer = pointer.IsChecked == true, Copies = copies.IsChecked == true ? folder : null,
                    History = history.IsChecked == true, Cards = cards.IsChecked == true,
                    Aids = aids.Where(k => k.Value.IsChecked == true).Aggregate(Aids.None, (a, k) => a | k.Key)
                }));
                if (forget) History.Clean(true);
                Close();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                await Message.Ask(this, e.Message, T("OK"));
            }
        }
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0,14,0,0), Spacing = 10,
            Children = { ActionButton("Cancel", Close), ActionButton("Save", Save, true) } };
        DockPanel.SetDock(footer, Dock.Bottom);
        var side = Panel(nav);
        scroll.Padding = new(8,0);
        side.Padding = new(6); side.Width = 202; side.VerticalAlignment = VerticalAlignment.Top;
        side.Margin = new(0,0,10,0);
        var menu = new ScrollViewer { Content = side };
        DockPanel.SetDock(menu, Dock.Left);
        Content = new DockPanel { Margin = new(16), Children = { footer, menu, Panel(scroll) } };
        ShowPage(index);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

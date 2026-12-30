using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>All settings in one place. Each one works and is remembered at once, so there is nothing to save or cancel.</summary>
sealed partial class SettingsWindow : Window
{
    bool filling;

    public SettingsWindow()
    {
        InitializeComponent();
        foreach (var action in App.MoreKeys)
        {
            var button = new Button { MinWidth = 190, Tag = action.Name };
            button.SetBinding(ToolTipProperty, Bind("Change shortcut"));
            button.Click += Keys_Click;
            DockPanel.SetDock(button, Dock.Right);
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            text.SetBinding(TextBlock.TextProperty, Bind(action.Text));
            KeyRows.Children.Add(new DockPanel { Style = (Style)FindResource("Row"), Children = { button, text } });
        }
        // The manifest of the package links projects, and which app opens them is chosen in Windows.
        if (App.InPackage) LinkBox.Visibility = Visibility.Collapsed;
        // On a low screen the parts scroll.
        MaxHeight = SystemParameters.WorkArea.Height;
        Fill();
        Lang.Changed += Fill;
        Closed += (_, _) => Lang.Changed -= Fill;
        // Some change elsewhere too: a guide pulled out of a ruler switches the guides on.
        Activated += (_, _) => Fill();
        // An open list keeps this key for itself.
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    void Fill()
    {
        filling = true;
        var choices = Choices.ToList();
        LanguageBox.ItemsSource = choices.Select(c => c.Name).ToList();
        LanguageBox.SelectedIndex = choices.FindIndex(c => c.Code == Lang.Choice);
        filling = false;
        KeysButton.Content = App.HotkeyName == null ? T("Change shortcut…") : Keys(App.HotkeyName);
        foreach (var button in KeyRows.Children.OfType<DockPanel>().Select(r => r.Children[0]).OfType<Button>())
            if (button.Tag is string name) button.Content = App.KeysFor(name) is { } keys ? Keys(keys.ToString()) : T("None");
        FillStart();
        LinkBox.IsChecked = FileLink.Linked;
        MagnifierBox.IsChecked = App.ShowsSelectionMagnifier;
        PointerBox.IsChecked = App.ShowsPointer;
        CopiesBox.IsChecked = PastSnips.CopiesFolder != null;
        CopiesRow.Visibility = PastSnips.CopiesFolder != null ? Visibility.Visible : Visibility.Collapsed;
        CopiesText.Text = PastSnips.CopiesFolder ?? "";
        PastBox.IsChecked = PastSnips.On;
        ForgetButton.Visibility = PastSnips.All.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var box in VideoBoxes.Children.OfType<CheckBox>()) box.IsChecked = box.Tag switch { "Sound" => RecordChoice.Sound, "Microphone" => RecordChoice.Microphone, "Clicks" => RecordChoice.Clicks, _ => RecordChoice.Keys };
        CardsBox.IsChecked = App.LeavesCards;
        foreach (var box in ViewBoxes.Children.OfType<CheckBox>()) box.IsChecked = EditorWindow.View.HasFlag(AidOf(box));
    }

    static Aids AidOf(CheckBox box) => Enum.Parse<Aids>((string)box.Tag);

    void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (filling || LanguageBox.SelectedIndex < 0) return;
        var code = Choices.ElementAt(LanguageBox.SelectedIndex).Code;
        // The list is filled anew with the language, which can't be done while it is still changing.
        Dispatcher.BeginInvoke(() => Lang.Choice = code);
    }

    void Keys_Click(object sender, RoutedEventArgs e)
    {
        App.Current.ChangeShortcut(this, (sender as FrameworkElement)?.Tag as string);
        Fill();
    }

    async void FillStart() => StartBox.IsChecked = await App.StartsWithWindows();

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        await App.StartWithWindows(StartBox.IsChecked == true);
        // Windows may have refused.
        FillStart();
    }

    void Link_Click(object sender, RoutedEventArgs e) => FileLink.Linked = LinkBox.IsChecked == true;

    void Magnifier_Click(object sender, RoutedEventArgs e) => App.ShowsSelectionMagnifier = MagnifierBox.IsChecked == true;

    void Pointer_Click(object sender, RoutedEventArgs e) => App.ShowsPointer = PointerBox.IsChecked == true;

    void Copies_Click(object sender, RoutedEventArgs e)
    {
        if (CopiesBox.IsChecked == true) CopiesFolder_Click(sender, e); else PastSnips.CopiesFolder = null;
        Fill();
    }

    void CopiesFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { InitialDirectory = PastSnips.CopiesFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog(this) == true) PastSnips.CopiesFolder = dialog.FolderName;
        Fill();
    }

    void Past_Click(object sender, RoutedEventArgs e) => PastSnips.On = PastBox.IsChecked == true;

    void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (Message.Ask(this, T("Delete all past snips? This can't be undone."), MessageBoxImage.None, T("Keep them"), T("Delete")) == 1) PastSnips.DeleteAll();
        Fill();
    }

    void Video_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)e.OriginalSource;
        bool on = box.IsChecked == true;
        switch (box.Tag)
        {
            case "Sound": RecordChoice.Sound = on; break;
            case "Microphone": RecordChoice.Microphone = on; break;
            case "Clicks": RecordChoice.Clicks = on; break;
            default: RecordChoice.Keys = on; break;
        }
    }

    void Cards_Click(object sender, RoutedEventArgs e) => App.LeavesCards = CardsBox.IsChecked == true;

    void View_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)e.OriginalSource;
        EditorWindow.SetAid(AidOf(box), box.IsChecked == true);
    }
}

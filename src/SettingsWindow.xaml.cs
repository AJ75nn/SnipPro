using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SnipPro;

/// <summary>All settings in one place. Each one works and is remembered at once, so there is nothing to save or cancel.</summary>
sealed partial class SettingsWindow : Window
{
    bool filling;

    public SettingsWindow()
    {
        InitializeComponent();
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
        ShowStart();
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
        App.Current.ChangeShortcut(this);
        Fill();
    }

    async void ShowStart() => StartBox.IsChecked = await App.StartsWithWindows();

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        await App.StartWithWindows(StartBox.IsChecked == true);
        // Windows may have refused.
        ShowStart();
    }

    void Cards_Click(object sender, RoutedEventArgs e) => App.LeavesCards = CardsBox.IsChecked == true;

    void View_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)e.OriginalSource;
        EditorWindow.SetAid(AidOf(box), box.IsChecked == true);
    }
}

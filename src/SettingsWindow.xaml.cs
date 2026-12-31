using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>All settings in one place. The controls hold a draft until Save.</summary>
sealed partial class SettingsWindow : Window
{
    readonly Dictionary<string, Shortcut?> shortcuts = [];
    readonly Dictionary<CheckBox, bool> initial = [];
    bool? startup;
    bool forget;
    RecordingProfile initialProfile = RecordingProfile.Balanced;
    bool syncing;
    Int32Rect? selectedArea;

    internal void ShowRecording(Int32Rect? area = null)
    {
        selectedArea = area;
        VideosTab.IsSelected = true;
        RefreshPreview();
    }

    RecordingProfile Profile
    {
        get
        {
            int height = RecordingProfile.Heights[Limit.SelectedIndex], fps = RecordingProfile.Speeds[Speed.SelectedIndex];
            var codec = (VideoCodec)Encoder.SelectedIndex;
            return codec == VideoCodec.X264
                ? new(height, fps, 0, codec, true, Crf.SelectedIndex + 1, (string)CpuPreset.SelectedItem, KeyInterval.SelectedIndex + 1)
                : new(height, fps, RecordingProfile.Rates[BitRate.SelectedIndex], codec, Engine.SelectedIndex == 1);
        }
    }

    void LoadProfile(RecordingProfile value)
    {
        syncing = true;
        Limit.SelectedIndex = Array.IndexOf(RecordingProfile.Heights, value.Resolution);
        Speed.SelectedIndex = Array.IndexOf(RecordingProfile.Speeds, value.Fps);
        BitRate.SelectedIndex = Array.IndexOf(RecordingProfile.Rates, value.Kbps);
        Encoder.SelectedIndex = (int)value.Codec;
        Engine.SelectedIndex = value.Cpu ? 1 : 0;
        Crf.SelectedIndex = value.Crf - 1;
        CpuPreset.SelectedItem = value.Preset;
        KeyInterval.SelectedIndex = value.KeyInterval - 1;
        syncing = false;
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (syncing) return;
        var profile = Profile;
        syncing = true;
        bool rgb = profile.Codec == VideoCodec.Rgb;
        bool x264 = profile.Codec == VideoCodec.X264;
        int preset = Array.IndexOf(RecordingProfile.Presets, profile);
        Preset.SelectedIndex = preset < 0 ? RecordingProfile.Presets.Length : preset;
        RateOptions.Visibility = x264 || rgb ? Visibility.Collapsed : Visibility.Visible;
        X264Options.Visibility = x264 ? Visibility.Visible : Visibility.Collapsed;
        BitRate.IsEnabled = Engine.IsEnabled = !rgb && !x264;
        Limit.IsEnabled = !rgb;
        syncing = false;
        bool audio = VideoBoxes.Children.OfType<CheckBox>().Any(b => b.Tag is "Sound" or "Microphone" && b.IsChecked == true);
        RecordPreview.Text = profile.Summary(selectedArea, audio);
        MuteSources.Visibility = (rgb || profile.Kbps == 64) && audio ? Visibility.Visible : Visibility.Collapsed;
        QualityNote.Text = !((ComboBoxItem)Encoder.SelectedItem).IsEnabled ? T("{0} is unavailable. Choose H.264.", profile.For(1920, 1080).CodecName)
            : x264 ? T("Lower CRF improves quality and increases size. Slower presets use more CPU.")
            : rgb ? T("Original RGB frames in .snippro. Size depends on motion. MP4 is a separate export.")
            : profile.Kbps == 64 ? T("For about 10 kB/s, switch off both audio sources. Motion can increase the size.") : "";
        QualityNote.Visibility = QualityNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void MuteSources_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in VideoBoxes.Children.OfType<CheckBox>().Where(b => b.Tag is "Sound" or "Microphone"))
            box.IsChecked = false;
        RefreshPreview();
    }

    public SettingsWindow()
    {
        InitializeComponent();
        Preset.ItemsSource = new[] { T("Small file"), T("Balanced") + (X264.Available ? " · x264" : " · H.264"), T("High quality"), T("Tiny file"), T("Lossless project"), T("Small file") + Ltr(" · 720p"), T("Custom…") };
        // In the order of VideoCodec. The last one needs its companion.
        Encoder.ItemsSource = new[] { "H.264 / AVC", "H.265 / HEVC", "AV1", "RGB 8-bit", "x264 / H.264 (CPU)" }[..(X264.Available ? 5 : 4)].Select(name => new ComboBoxItem { Content = name }).ToArray();
        Crf.ItemsSource = Enumerable.Range(1, 51);
        CpuPreset.ItemsSource = RecordingProfile.CpuPresets;
        KeyInterval.ItemsSource = Enumerable.Range(1, 1000);
        Limit.ItemsSource = RecordingProfile.Heights.Select(h => h == 0 ? T("Source") : Ltr($"≤ {h}p")).ToArray();
        Speed.ItemsSource = RecordingProfile.Speeds;
        BitRate.ItemsSource = RecordingProfile.Rates.Select(k => k == 0 ? T("Automatic") : Ltr($"{k / 1000d:0.###} Mbps")).ToArray();
        Engine.ItemsSource = new[] { T("Automatic") + " (GPU / CPU)", "CPU" };
        Preset.SelectionChanged += (_, _) =>
        {
            if (syncing || Preset.SelectedIndex < 0) return;
            if (Preset.SelectedIndex < RecordingProfile.Presets.Length)
                LoadProfile(RecordingProfile.Presets[Preset.SelectedIndex]);
        };
        Encoder.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            if (Profile.Codec == VideoCodec.Rgb) LoadProfile(RecordingProfile.Lossless with { Fps = Profile.Fps });
            else if (Profile.Codec == VideoCodec.X264) LoadProfile(Profile);
            else LoadProfile(Profile with { Cpu = false });
        };
        foreach (var box in new[] { Limit, Speed, BitRate, Engine, Crf, CpuPreset, KeyInterval })
            box.SelectionChanged += (_, _) => RefreshPreview();
        foreach (var box in VideoBoxes.Children.OfType<CheckBox>()) box.Click += (_, _) => RefreshPreview();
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
        Loaded += async (_, _) =>
        {
            try
            {
                startup = StartBox.IsChecked = await App.StartsWithWindows();
                StartBox.IsEnabled = true;
            }
            catch (Exception ex) { StartBox.ToolTip = ex.Message; }
            // What a graphics card offers and what works are not the same, and trying it takes a moment.
            foreach (var codec in new[] { VideoCodec.Hevc, VideoCodec.Av1 }) Offer(codec, await Task.Run(() => Recorder.Works(codec)));
        };
        // An open list keeps this key for itself.
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    internal void Offer(VideoCodec codec, bool works)
    {
        ((ComboBoxItem)Encoder.Items[(int)codec]).IsEnabled = works;
        RefreshPreview();
    }

    void Fill()
    {
        var choices = Choices.ToList();
        LanguageBox.ItemsSource = choices.Select(c => c.Name).ToList();
        LanguageBox.SelectedIndex = choices.FindIndex(c => c.Code == Lang.Choice);
        KeysButton.Content = App.HotkeyName == null ? T("Change shortcut…") : Keys(App.HotkeyName);
        foreach (var button in KeyRows.Children.OfType<DockPanel>().Select(r => r.Children[0]).OfType<Button>())
            if (button.Tag is string name) button.Content = App.KeysFor(name) is { } keys ? Keys(keys.ToString()) : T("None");
        void Set(CheckBox box, bool on) => box.IsChecked = initial[box] = on;
        Set(LinkBox, FileLink.Linked);
        Set(ReduceBox, Motion.Reduced);
        Set(MagnifierBox, App.ShowsSelectionMagnifier);
        Set(PointerBox, App.ShowsPointer);
        Set(CopiesBox, PastSnips.CopiesFolder != null);
        CopiesRow.Visibility = PastSnips.CopiesFolder != null ? Visibility.Visible : Visibility.Collapsed;
        CopiesText.Text = PastSnips.CopiesFolder ?? "";
        Set(PastBox, PastSnips.On);
        ForgetButton.Visibility = PastSnips.All.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var box in VideoBoxes.Children.OfType<CheckBox>())
            Set(box, box.Tag switch
            {
                "Sound" => RecordChoice.Sound, "Microphone" => RecordChoice.Microphone, "Camera" => RecordChoice.Camera,
                "Hardware" => RecordChoice.Hardware, "Clicks" => RecordChoice.Clicks, _ => RecordChoice.Keys
            });
        LoadProfile(initialProfile = RecordingProfile.Current);
        Set(CardsBox, App.LeavesCards);
        foreach (var box in ViewBoxes.Children.OfType<CheckBox>()) Set(box, EditorWindow.View.HasFlag(AidOf(box)));
    }

    static Aids AidOf(CheckBox box) => Enum.Parse<Aids>((string)box.Tag);

    void Keys_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        string name = button.Tag as string ?? "";
        Shortcut? current = shortcuts.TryGetValue(name, out var draft) ? draft : App.ShortcutFor(name);
        if (App.Current.ChooseShortcut(this, name, current, out var value))
        {
            shortcuts[name] = value;
            button.Content = value is Shortcut key ? Keys(key.ToString()) : T("None");
        }
    }

    void Copies_Click(object sender, RoutedEventArgs e)
    {
        if (CopiesBox.IsChecked == true) CopiesFolder_Click(sender, e);
        CopiesRow.Visibility = CopiesBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    void CopiesFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { InitialDirectory = CopiesText.Text.Length > 0 ? CopiesText.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog(this) == true) CopiesText.Text = dialog.FolderName;
        CopiesBox.IsChecked = CopiesText.Text.Length > 0;
    }

    void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (Message.Ask(this, T("Delete all past snips? This can't be undone."), MessageBoxImage.None, T("Keep them"), T("Delete")) != 1) return;
        forget = true;
        ForgetButton.IsEnabled = false;
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IsEnabled = false;
            await Apply();
            Close();
        }
        catch (Exception ex) { Message.Show(ex.Message, MessageBoxImage.Warning, this); }
        finally { IsEnabled = true; }
    }

    internal async Task Apply()
    {
        if (shortcuts.Count > 0) App.Current.ApplyShortcuts(shortcuts);
        if (startup.HasValue && StartBox.IsChecked != startup) await App.StartWithWindows(StartBox.IsChecked == true);
        bool Changed(CheckBox box) => box.IsChecked != initial[box];
        if (!App.InPackage && Changed(LinkBox)) FileLink.Linked = LinkBox.IsChecked == true;
        if (Changed(ReduceBox)) Motion.Reduced = ReduceBox.IsChecked == true;
        if (Changed(MagnifierBox)) App.ShowsSelectionMagnifier = MagnifierBox.IsChecked == true;
        if (Changed(PointerBox)) App.ShowsPointer = PointerBox.IsChecked == true;
        if (Changed(CopiesBox) || CopiesBox.IsChecked == true && CopiesText.Text != PastSnips.CopiesFolder)
            PastSnips.CopiesFolder = CopiesBox.IsChecked == true ? CopiesText.Text : null;
        if (Changed(PastBox)) PastSnips.On = PastBox.IsChecked == true;
        if (Profile != initialProfile) RecordingProfile.Current = Profile;
        if (Changed(CardsBox)) App.LeavesCards = CardsBox.IsChecked == true;
        foreach (var box in VideoBoxes.Children.OfType<CheckBox>().Where(Changed))
        {
            bool on = box.IsChecked == true;
            switch (box.Tag)
            {
                case "Sound": RecordChoice.Sound = on; break;
                case "Microphone": RecordChoice.Microphone = on; break;
                case "Camera": RecordChoice.Camera = on; break;
                case "Hardware": RecordChoice.Hardware = on; break;
                case "Clicks": RecordChoice.Clicks = on; break;
                case "Keys": RecordChoice.Keys = on; break;
            }
        }
        foreach (var box in ViewBoxes.Children.OfType<CheckBox>().Where(Changed)) EditorWindow.SetAid(AidOf(box), box.IsChecked == true);
        if (LanguageBox.SelectedIndex >= 0 && Choices.ElementAt(LanguageBox.SelectedIndex).Code != Lang.Choice)
            Lang.Choice = Choices.ElementAt(LanguageBox.SelectedIndex).Code;
        if (forget) PastSnips.DeleteAll();
        Fill();
    }
}

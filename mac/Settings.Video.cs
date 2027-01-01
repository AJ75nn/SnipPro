using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace SnipPro;

sealed partial class Settings
{
    static Func<Preferences, Preferences> VideoPage(StackPanel page, Preferences p)
    {
        page.Children.Add(Note(Lang.Code == "fa" ? "در این نسخهٔ مک فقط تنظیمات ذخیره می‌شود. ضبط ویدئو، صدا و وب‌کم فعال نیست." :
            "This preview saves the profile only. Video, audio and webcam capture are unavailable."));
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12, RowSpacing = 8 };
        page.Children.Add(grid);
        int count = 0;
        ComboBox Choice(string name, IEnumerable<string> values)
        {
            var choice = new ComboBox { ItemsSource = values.ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch, FlowDirection = FlowDirection.LeftToRight };
            AutomationProperties.SetName(choice,T(name));
            var field = new StackPanel { Spacing = 4, Children = { Note(name),choice } };
            if (count%2 == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(field,count/2); Grid.SetColumn(field,count%2);
            grid.Children.Add(field);
            count++;
            return choice;
        }
        var profiles = RecordingProfile.Presets;
        var preset = Choice("Recording quality", [T("Small file"), T("Balanced")+" · x264", T("High quality"), T("Tiny file"), T("Lossless project"), T("Small file")+" · 720p",T("Custom…")]);
        var codec = Choice("Encoder", ["H.264 / AVC","H.265 / HEVC","AV1","RGB 8-bit","x264 / H.264 (CPU)"]);
        var height = Choice("Resolution",RecordingProfile.Heights.Select(v => v == 0 ? T("Source") : $"≤ {v}p"));
        var fps = Choice("Pictures per second",RecordingProfile.Speeds.Select(v => v.ToString()));
        var rate = Choice("Video bitrate",RecordingProfile.Rates.Select(v => v == 0 ? T("Automatic") : $"{v/1000d:0.###} Mbps"));
        var engine = Choice("Hardware acceleration",[T("Automatic")+" (GPU / CPU)","CPU"]);
        var crf = Choice("Quality (CRF)",Enumerable.Range(1,51).Select(v => v.ToString()));
        var cpu = Choice("Encoder preset",RecordingProfile.CpuPresets);
        var interval = Choice("Keyframe interval (frames)",Enumerable.Range(1,1000).Select(v => v.ToString()));
        bool updating = false;
        void Update()
        {
            bool x = codec.SelectedIndex == (int)VideoCodec.X264, rgb = codec.SelectedIndex == (int)VideoCodec.Rgb;
            rate.IsEnabled = engine.IsEnabled = !x && !rgb;
            height.IsEnabled = !rgb;
            crf.IsEnabled = cpu.IsEnabled = interval.IsEnabled = x;
            if (x || rgb) { rate.SelectedIndex = 0; engine.SelectedIndex = 1; }
            if (rgb) height.SelectedIndex = RecordingProfile.Heights.Length - 1;
        }
        void Set(RecordingProfile profile)
        {
            updating = true;
            int index = Array.IndexOf(profiles,profile);
            preset.SelectedIndex = index < 0 ? profiles.Length : index;
            codec.SelectedIndex = (int)profile.Codec;
            height.SelectedIndex = Array.IndexOf(RecordingProfile.Heights,profile.Resolution);
            fps.SelectedIndex = Array.IndexOf(RecordingProfile.Speeds,profile.Fps);
            rate.SelectedIndex = Array.IndexOf(RecordingProfile.Rates,profile.Kbps);
            engine.SelectedIndex = profile.Cpu ? 1 : 0;
            crf.SelectedIndex = profile.Crf-1;
            cpu.SelectedIndex = Array.IndexOf(RecordingProfile.CpuPresets,profile.Preset);
            interval.SelectedIndex = profile.KeyInterval-1;
            Update();
            updating = false;
        }
        Set(p.Video);
        preset.SelectionChanged += (_,_) =>
        {
            if (!updating && preset.SelectedIndex >= 0 && preset.SelectedIndex < profiles.Length) Set(profiles[preset.SelectedIndex]);
        };
        foreach (var item in new[] { codec,height,fps,rate,engine,crf,cpu,interval })
            item.SelectionChanged += (_,_) =>
            {
                if (updating) return;
                updating = true;
                preset.SelectedIndex = profiles.Length;
                Update();
                updating = false;
            };
        var mic = Check(page,"Record the microphone",p.Microphone);
        var sound = Check(page,"Record the sound of the computer",p.SystemAudio);
        page.Children.Add(ActionButton("Turn off audio",() => mic.IsChecked = sound.IsChecked = false));
        var camera = Check(page,"Webcam",p.Webcam);
        var hardware = Check(page,"Hardware acceleration for export",p.HardwareExport);
        var clicks = Check(page,"Show clicks",p.Clicks);
        var keys = Check(page,"Show shortcuts, but never what you type",p.ShowKeys);
        return current => current with
        {
            Video = new RecordingProfile(RecordingProfile.Heights[height.SelectedIndex],RecordingProfile.Speeds[fps.SelectedIndex],
                RecordingProfile.Rates[rate.SelectedIndex],(VideoCodec)codec.SelectedIndex,engine.SelectedIndex == 1,crf.SelectedIndex+1,
                RecordingProfile.CpuPresets[cpu.SelectedIndex], interval.SelectedIndex+1),
            Microphone = mic.IsChecked == true, SystemAudio = sound.IsChecked == true, Webcam = camera.IsChecked == true,
            HardwareExport = hardware.IsChecked == true, Clicks = clicks.IsChecked == true, ShowKeys = keys.IsChecked == true
        };
    }
}

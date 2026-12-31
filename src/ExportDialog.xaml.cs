using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>Asks how to save a video, saves it, and shows how far it is.</summary>
sealed partial class ExportDialog : Window
{
    static readonly int[] Rates = [0, 1, 2, 4, 6, 8, 12, 20, 40];
    static readonly double[] Sizes = [1, 0.75, 0.5, 0.25];
    // Times in a GIF are whole hundredths of a second, and most programs play anything faster than 20 slowly.
    static readonly int[] VideoFps = [60, 30, 15, 24, 25, 50, 8], GifFps = [20, 10, 5];

    // Kept for the next video.
    static (int Size, int Fps) lastVideo = (0, 1), gif = (2, 1);
    (int Size, int Fps) video = lastVideo;

    readonly PaintDocument doc;
    readonly Reel reel;
    CancellationTokenSource? running;
    bool filling;

    /// <summary>Where it was saved.</summary>
    public string? Saved { get; private set; }

    public ExportDialog(PaintDocument doc, Reel reel)
    {
        (this.doc, this.reel) = (doc, reel);
        InitializeComponent();
        filling = true;
        RateBox.ItemsSource = Rates.Select(rate => rate == 0 ? T("Automatic") : Ltr($"{rate} Mbps")).ToList();
        RateBox.SelectedIndex = 0;
        if (doc.Film?.Recording is { } plan && Array.IndexOf(VideoFps, plan.Fps) is int index && index >= 0)
            video = (0, index);
        if (reel.Lossless) ProjectKind.IsChecked = true;
        Fill();
    }

    bool Gif => GifKind.IsChecked == true;

    internal ExportChoice Choice => new(Gif, Sizes[Math.Max(0, SizeBox.SelectedIndex)], (Gif ? GifFps : VideoFps)[Math.Max(0, FpsBox.SelectedIndex)],
        Gif ? 0 : Rates[RateBox.SelectedIndex]);

    void Fill()
    {
        filling = true;
        SizeBox.ItemsSource = Sizes.Select(s => new ExportChoice(Gif, s, 30).SizeOf(doc) is var (w, h) ? Ltr($"{w} × {h}") : "").ToList();
        FpsBox.ItemsSource = (Gif ? GifFps : VideoFps).Select(f => f.ToString()).ToList();
        (SizeBox.SelectedIndex, FpsBox.SelectedIndex) = Gif ? gif : video;
        filling = false;
        Options.IsEnabled = ProjectKind.IsChecked != true;
        RateRow.Visibility = VideoKind.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ShowNote();
    }

    void ShowNote()
    {
        double length = doc.Film!.Duration;
        if (VideoKind.IsChecked == true && (Choice.TargetMbps > 0 || doc.Film.Recording != null))
        {
            if (FilmExport.UsesX264(doc, Choice) && doc.Film.Recording is { } recording)
            {
                Note.Text = Ltr($"x264 · CRF {recording.Crf} · {recording.Preset}") + "  " + T("Size depends on motion.");
                return;
            }
            double megabytes = (Choice.Bitrate(doc, reel) / 8 + (reel.HasSound ? 24000 : 0)) * length / 1_000_000;
            string codec = FilmExport.CanReuse(doc, reel, Choice) ? doc.Film.Recording?.CodecName ?? "H.264" : "H.264";
            Note.Text = Ltr(codec + " · ") + T("Estimated size: {0} MB", Ltr($"{megabytes:0.##}"));
            return;
        }
        Note.Text = ProjectKind.IsChecked == true ? T("The project holds the whole recording, also what you cut out or covered.")
            : Gif && length > ExportChoice.LongestGif ? T("Only the first {0} seconds are saved. A longer GIF would be too large to share.", ExportChoice.LongestGif)
            : "";
    }

    void Kind_Click(object sender, RoutedEventArgs e) => Fill();

    void Option_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (filling) return;
        ShowNote();
        if (Gif) gif = (SizeBox.SelectedIndex, FpsBox.SelectedIndex);
        else
        {
            video = (SizeBox.SelectedIndex, FpsBox.SelectedIndex);
            if (doc.Film?.Recording == null) lastVideo = video;
        }
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        bool project = ProjectKind.IsChecked == true;
        string ending = project ? ".snippro" : Gif ? ".gif" : ".mp4";
        var dialog = new SaveFileDialog
        {
            Filter = (project ? T("SnipPro project (keeps everything editable)") : Gif ? "GIF" : T("Video")) + "|*" + ending, DefaultExt = ending,
            FileName = reel.Name is { } name ? Path.GetFileNameWithoutExtension(name) : Dated("Recording"), DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        };
        if (dialog.ShowDialog(this) != true) return;
        if (await Run(dialog.FileName, project)) DialogResult = true;
    }

    /// <summary>Saves in the background. False when it was cancelled or failed.</summary>
    internal async Task<bool> Run(string path, bool project)
    {
        if (!project && string.Equals(Path.GetFullPath(path), Path.GetFullPath(reel.Path), StringComparison.OrdinalIgnoreCase))
        {
            // It is still being read, frame by frame.
            Message.Show(T("The video that is open can't be replaced. Choose another name."), MessageBoxImage.Information, this);
            return false;
        }
        var choice = Choice;
        Choices.IsEnabled = Options.IsEnabled = SaveButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = project;
        var stop = running = new CancellationTokenSource();
        var done = new Progress<double>(part => Progress.Value = part);
        var film = doc.Snapshot();
        try
        {
            await Task.Run(() =>
            {
                if (project) ProjectFile.Save(film, path, reel);
                else FilmExport.Save(film, reel, path, choice, ((IProgress<double>)done).Report, stop.Token);
            });
            Saved = path;
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception x) when (x is COMException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
        {
            Message.Show($"{T("Could not save the video.")}\n\n{x.Message}", MessageBoxImage.Error, this);
            return false;
        }
        finally
        {
            running = null;
            Choices.IsEnabled = SaveButton.IsEnabled = true;
            Progress.Visibility = Visibility.Hidden;
            Fill();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (running == null) return;
        // The first Cancel ends the saving, the next one closes the window.
        e.Cancel = true;
        running.Cancel();
    }
}

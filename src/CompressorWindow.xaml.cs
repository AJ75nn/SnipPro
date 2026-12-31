using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>How a file size is shared out between picture and sound. In decimal MB and kb/s, with room for the sample tables and headers of the file.</summary>
readonly record struct CompressionBudget(double Seconds, bool Sound)
{
    public const int MinRate = 64, MaxRate = 60000;
    /// <summary>The rates that the AAC encoder of Windows knows.</summary>
    static readonly int[] SoundRates = [192, 160, 128, 96];

    /// <summary>The sound that goes with a picture of this rate: at most a fifth of the file, as long as there is a lower rate.</summary>
    public int SoundRate(int kbps) => !Sound ? 0 : SoundRates.FirstOrDefault(rate => kbps >= 4 * rate, SoundRates[^1]);

    public double Size(int kbps) => (kbps + SoundRate(kbps)) * Seconds / 8000 * 1.02 + 0.006;

    /// <summary>The highest rate for the picture that stays below a size.</summary>
    public int Rate(double mb)
    {
        double total = (mb - 0.006) * 8000 / (1.02 * Seconds) + 1e-6;
        int top = MaxRate;
        if (Sound)
            foreach (int rate in SoundRates)
            {
                if (total - rate >= 4 * rate || rate == SoundRates[^1]) { total -= rate; break; }
                // A little more would call for the better sound, which no longer fits.
                top = 4 * rate - 1;
            }
        return (int)Math.Clamp(Math.Floor(total), 0, top);
    }

    public static double[] Scales(int width, int height)
    {
        double full = Math.Min(1, Math.Min(4096.0 / width, 2304.0 / height));
        return new[] { full, full * 0.75, full * 0.5, full * 0.25 }
            .Where(s => s == full || Math.Min(width, height) * s >= Recorder.MinSide).ToArray();
    }

    /// <summary>
    /// The size to begin with. Text stays sharper at its own size, even with few bits, and a still desktop needs hardly any. So this only shrinks what can't fit,
    /// and <see cref="ExportChoice.Smaller"/> does the rest when the file shows how much there is to see.
    /// </summary>
    public static double AutoScale(double[] scales, int width, int height, int fps, int kbps) =>
        scales.FirstOrDefault(s => width * (double)height * s * s * fps * 0.005 <= kbps * 1000, scales.Last());
}

sealed partial class CompressorWindow : Window
{
    readonly PaintDocument doc;
    readonly Reel reel;
    readonly CompressionBudget budget;
    readonly double[] scales;
    readonly double sourceMb;
    readonly int fps;
    bool syncing;
    string? sample;
    CancellationTokenSource? running;
    internal ExportChoice? Choice { get; private set; }

    public CompressorWindow(PaintDocument doc, Reel reel)
    {
        InitializeComponent();
        (this.doc, this.reel) = (doc, reel);
        budget = new CompressionBudget(doc.Film!.Duration, reel.HasSound);
        fps = doc.Film.Recording?.Fps ?? 30;
        sourceMb = (reel.Own ? reel.Files.Sum(f => new FileInfo(f.Path).Length) : new FileInfo(reel.Path).Length) / 1e6;
        Still.Source = reel.First;
        OriginalName.Text = Path.GetFileName(reel.Path);
        string type = reel.Lossless ? "RGB" : Path.GetExtension(reel.Path).TrimStart('.').ToUpperInvariant();
        Original.Text = $"{type}   ·   {reel.Width} × {reel.Height}   ·   {Timeline.Clock(reel.Length, true)}\n" +
            $"{sourceMb:N3} MB   ·   {sourceMb * 8000 / reel.Length:N0} kb/s";
        if (reel.Own && reel.HasSound) Original.Text += "   + WAV";
        OutputName.Text = (reel.Name == null ? Dated("Recording") : Path.GetFileNameWithoutExtension(reel.Name)) + " - " + T("Video");
        Length.Text = Timeline.Clock(budget.Seconds, true);
        Format.ItemsSource = new[] { "MP4", "3GP" };
        Format.SelectedIndex = 0;
        scales = CompressionBudget.Scales(doc.Width, doc.Height);
        Resolution.ItemsSource = scales.Select(s => Dimensions(new ExportChoice(false, s, fps))).Prepend(T("Automatic")).ToArray();
        Resolution.SelectedIndex = 0;
        Budget.Minimum = Math.Ceiling(budget.Size(CompressionBudget.MinRate) * 1000) / 1000;
        Budget.Maximum = Math.Max(Budget.Minimum, Math.Min(budget.Size(CompressionBudget.MaxRate), Math.Max(sourceMb, budget.Size(1000))));
        Budget.SmallChange = Math.Max(0.001, Budget.Maximum / 100);
        Budget.LargeChange = Budget.SmallChange * 10;
        Target.TextChanged += (_, _) => Update(Target);
        Budget.ValueChanged += (_, _) => Update(Budget);
        Rate.TextChanged += (_, _) => Update(Rate);
        Resolution.SelectionChanged += (_, _) => Update(Resolution);
        Format.SelectionChanged += (_, _) => Update(Format);
        OutputName.TextChanged += (_, _) => Update(OutputName);
        Target.Text = Math.Clamp(sourceMb * 0.7, Budget.Minimum, Budget.Maximum).ToString("0.###");
        Loaded += async (_, _) =>
        {
            if (!RecordChoice.Hardware) return;
            string[] encoders = await Task.Run(() => VideoAcceleration.Encoders);
            Devices.Text = T("Hardware acceleration") + " · " + (encoders.Length == 0 ? "CPU" : string.Join(", ", encoders));
        };
    }

    string Dimensions(ExportChoice choice)
    {
        var (width, height) = choice.SizeOf(doc);
        return Ltr($"{width} × {height}");
    }

    void Update(object sender)
    {
        if (syncing) return;
        syncing = true;
        try
        {
            ClearSample();
            Choice = null;
            Status.Text = "";
            Reduction.Text = "";
            Estimate.Text = $"{Budget.Minimum:0.###} – {budget.Size(CompressionBudget.MaxRate):0.###} MB";
            if (sender == Budget) Target.Text = Budget.Value.ToString("0.###");
            int rate;
            double mb;
            if (sender == Rate)
            {
                if (!int.TryParse(Rate.Text, out rate) || rate is < CompressionBudget.MinRate or > CompressionBudget.MaxRate)
                {
                    Estimate.Text = $"{CompressionBudget.MinRate} – {CompressionBudget.MaxRate} kb/s";
                    return;
                }
                mb = budget.Size(rate);
                Target.Text = mb.ToString("0.######");
            }
            else
            {
                if (!double.TryParse(Target.Text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out mb) ||
                    !double.IsFinite(mb) || mb < budget.Size(CompressionBudget.MinRate) - 0.000001 || mb > budget.Size(CompressionBudget.MaxRate) + 0.000001) return;
                rate = Math.Max(CompressionBudget.MinRate, budget.Rate(mb));
                Rate.Text = rate.ToString();
            }
            if (mb > Budget.Maximum) Budget.Maximum = mb;
            Budget.Value = mb;
            Reduction.Text = $"{(mb / sourceMb - 1) * 100:+0.0;-0.0;0.0}%";
            bool free = Resolution.SelectedIndex <= 0;
            double scale = free ? CompressionBudget.AutoScale(scales, doc.Width, doc.Height, fps, rate) : scales[Resolution.SelectedIndex - 1];
            Choice = new ExportChoice(false, scale, fps, TargetKbps: rate, SoundKbps: budget.SoundRate(rate), MaxBytes: (long)(mb * 1e6), MayShrink: free);
            Estimate.Text = $"{Dimensions(Choice)}   ·   {T("{0} fps", fps)}   ·   {T("Estimated size: {0} MB", mb.ToString("0.###"))}";
        }
        finally
        {
            Preview.IsEnabled = Choice != null;
            string name = OutputName.Text.Trim();
            Compress.IsEnabled = Choice != null && name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.');
            syncing = false;
        }
    }

    string Extension => "." + ((string)Format.SelectedItem).ToLowerInvariant();

    void Back_Click(object sender, RoutedEventArgs e) => Close();

    async void Preview_Click(object sender, RoutedEventArgs e)
    {
        ClearSample();
        string path = Path.Combine(reel.Folder, $"preview-{Guid.NewGuid():N}{Extension}");
        if (!await Render(path, true)) return;
        sample = path;
        Player.Source = new Uri(path);
        Player.Visibility = Visibility.Visible;
        Still.Visibility = Visibility.Collapsed;
        Player.Play();
    }

    void PlaybackFailed(object sender, ExceptionRoutedEventArgs e)
    {
        Status.Text = e.ErrorException.Message;
        ClearSample();
    }

    void ClearSample()
    {
        if (sample == null) return;
        Player.Close();
        Player.Source = null;
        Player.Visibility = Visibility.Collapsed;
        Still.Visibility = Visibility.Visible;
        try { File.Delete(sample); }
        catch (IOException) { } // Reel disposal also clears its temporary folder.
        sample = null;
    }

    async void Compress_Click(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog
        {
            Filter = $"{Format.SelectedItem}|*{Extension}", FileName = OutputName.Text.Trim() + Extension,
            DefaultExt = Extension, DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            OverwritePrompt = false
        };
        if (save.ShowDialog(this) != true) return;
        if (File.Exists(save.FileName) || !Path.GetExtension(save.FileName).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = T("Choose a new file name") + " (" + Extension + ")";
            return;
        }
        ClearSample();
        await Render(save.FileName, false);
    }

    internal async Task<bool> Render(string path, bool preview)
    {
        if (running != null || Choice is not { } choice) return false;
        using var cancel = running = new CancellationTokenSource();
        Fields.IsEnabled = Compress.IsEnabled = Preview.IsEnabled = false;
        Back.Content = T("Cancel");
        Progress.Value = 0;
        Progress.Visibility = Visibility.Visible;
        Status.Text = "";
        IProgress<double> progress = new Progress<double>(p => Progress.Value = p);
        IProgress<int> again = new Progress<int>(pass => { if (running != null) Status.Text = T("Fitting the size, pass {0}…", pass); });
        try
        {
            // To fit, the picture may have become smaller than planned.
            var (width, height) = await Task.Run(() =>
            {
                FilmExport.Save(doc, reel, path, choice, progress.Report, cancel.Token, preview ? 5 : null, overwrite: false, again.Report);
                using var made = new VideoReader(path);
                return (made.Width, made.Height);
            });
            if (preview) return true;
            long size = new FileInfo(path).Length;
            string saved = (size / 1e6).ToString("N3");
            Status.Text = (size <= choice.MaxBytes ? $"{T("Saved")} · {saved} MB" : T("Saved, but the video could not be made smaller than {0} MB.", saved)) + Ltr($"   ·   {width} × {height}") + $"\n{path}";
            return true;
        }
        catch (OperationCanceledException) { Status.Text = ""; return false; }
        catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            Status.Text = T("Could not save the video.") + " " + ex.Message;
            return false;
        }
        finally
        {
            running = null;
            Fields.IsEnabled = Compress.IsEnabled = Preview.IsEnabled = true;
            Progress.Visibility = Visibility.Hidden;
            Back.Content = T("Back");
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (running != null) { e.Cancel = true; running.Cancel(); }
        else ClearSample();
    }
}

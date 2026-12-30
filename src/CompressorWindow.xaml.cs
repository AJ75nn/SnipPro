using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace SnipPro;

// Decimal MB and kb/s. Allow room for AAC, sample tables and the MP4/3GP headers.
readonly record struct CompressionBudget(double Seconds, bool Sound)
{
    public const int MinRate = 64, MaxRate = 60000;
    double Audio => Sound ? 192 : 0;
    public double Size(int kbps) => (kbps + Audio) * Seconds / 8000 * 1.02 + 0.006;

    public int Rate(double mb) => (int)Math.Clamp(Math.Floor((mb - 0.006) * 8000 / (1.02 * Seconds) - Audio + 1e-6), 0, MaxRate);

    public static double[] Scales(int width, int height)
    {
        double full = Math.Min(1, Math.Min(4096.0 / width, 2304.0 / height));
        return new[] { full, full * 0.75, full * 0.5, full * 0.25 }
            .Where(s => s == full || Math.Min(width, height) * s >= Recorder.MinSide).ToArray();
    }

    public static double AutoScale(double[] scales, int width, int height, int kbps) =>
        scales.FirstOrDefault(s => width * (double)height * s * s * 30 * 0.075 <= kbps * 1000, scales.Last());
}

sealed partial class CompressorWindow : Window
{
    readonly PaintDocument doc;
    readonly Reel reel;
    readonly CompressionBudget budget;
    readonly double[] scales;
    readonly double sourceMb;
    bool syncing;
    string? sample;
    CancellationTokenSource? running;
    internal ExportChoice? Choice { get; private set; }

    public CompressorWindow(PaintDocument doc, Reel reel)
    {
        InitializeComponent();
        (this.doc, this.reel) = (doc, reel);
        budget = new CompressionBudget(doc.Film!.Duration, reel.HasSound);
        sourceMb = (reel.Own ? reel.Files.Sum(f => new FileInfo(f.Path).Length) : new FileInfo(reel.Path).Length) / 1e6;
        Still.Source = reel.First;
        OriginalName.Text = Path.GetFileName(reel.Path);
        string type = Path.GetExtension(reel.Path).TrimStart('.').ToUpperInvariant();
        Original.Text = $"{type}   ·   {reel.Width} × {reel.Height}   ·   {Timeline.Clock(reel.Length, true)}\n" +
            $"{sourceMb:N3} MB   ·   {sourceMb * 8000 / reel.Length:N0} kb/s";
        if (reel.Own && reel.HasSound) Original.Text += "   + WAV";
        OutputName.Text = (reel.Name == null ? Dated("Recording") : Path.GetFileNameWithoutExtension(reel.Name)) + " - " + T("Video");
        Length.Text = Timeline.Clock(budget.Seconds, true);
        Format.ItemsSource = new[] { "MP4", "3GP" };
        Format.SelectedIndex = 0;
        scales = CompressionBudget.Scales(doc.Width, doc.Height);
        Resolution.ItemsSource = scales.Select(s => Dimensions(new ExportChoice(false, s, 30))).Prepend(T("Automatic")).ToArray();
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
            double scale = Resolution.SelectedIndex > 0 ? scales[Resolution.SelectedIndex - 1] : CompressionBudget.AutoScale(scales, doc.Width, doc.Height, rate);
            Choice = new ExportChoice(false, scale, 30, TargetKbps: rate);
            Estimate.Text = $"{Dimensions(Choice)}   ·   {T("Estimated size: {0} MB", mb.ToString("0.###"))}";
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
        try
        {
            await Task.Run(() => FilmExport.Save(doc, reel, path, choice, progress.Report, cancel.Token, preview ? 5 : null, overwrite: false));
            if (!preview) Status.Text = $"{T("Saved")} · {new FileInfo(path).Length / 1e6:N3} MB   {path}";
            return true;
        }
        catch (OperationCanceledException) { return false; }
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

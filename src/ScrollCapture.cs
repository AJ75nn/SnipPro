using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>
/// Joins pictures of a scrolling area into one long picture. Parts that stay put at the top and bottom, such as page headers,
/// are recognised and used only once.
/// </summary>
sealed class Stitcher
{
    /// <summary>Row samples; comparing these instead of every pixel is fast and forgives tiny differences in text smoothing.</summary>
    const int Columns = 48;
    /// <summary>An average difference (of 255) up to this is a match in any case.</summary>
    const double Sure = 3;
    /// <summary>Up to this it is a match if every other distance fits clearly worse. Programs smooth text differently after scrolling.</summary>
    const double Likely = 12;

    readonly int width, height;
    readonly int ignoreRight;
    readonly List<int> page = [];
    int[] last;
    float[][] lastRows;
    int footer, usualStep;

    /// <param name="ignoreRight">Columns at the right edge left out of the comparison, because the scrollbar moves there.</param>
    public Stitcher(BitmapSource first, int ignoreRight)
    {
        (width, height, this.ignoreRight) = (first.PixelWidth, first.PixelHeight, Math.Min(ignoreRight, first.PixelWidth / 4));
        last = Imaging.Pixels(first);
        lastRows = Rows(last);
        page.AddRange(last);
    }

    public int Height => page.Count / width;
    /// <summary>Pixels the content moved in the latest step.</summary>
    public int LastStep { get; private set; }

    public BitmapSource Result => Imaging.FromPixels([.. page], width, Height);

    float[][] Rows(int[] pixels)
    {
        var rows = new float[height][];
        int used = width - ignoreRight;
        for (int y = 0; y < height; y++)
        {
            var row = new float[Math.Min(Columns, used)];
            for (int c = 0; c < row.Length; c++)
            {
                int from = c * used / row.Length, to = (c + 1) * used / row.Length, sum = 0;
                for (int x = from; x < to; x++) { int p = pixels[y * width + x]; sum += (p >> 16 & 255) * 3 + (p >> 8 & 255) * 6 + (p & 255); }
                row[c] = sum / 10f / (to - from);
            }
            rows[y] = row;
        }
        return rows;
    }

    static double Difference(float[] a, float[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }

    static bool IsPlain(float[] row) => row.Max() - row.Min() < 2;

    /// <summary>Adds the next picture. False when nothing moved, or when it does not fit on so joining would be a guess.</summary>
    /// <param name="expected">Distance the page should have moved; decides when only blank space overlaps.</param>
    public bool Add(BitmapSource next, int expected = 0)
    {
        LastStep = 0;
        var pixels = Imaging.Pixels(next);
        var rows = Rows(pixels);

        // Rows that did not move at the top and bottom belong to a fixed header and footer.
        int head = 0, foot = 0;
        while (head < height && Difference(lastRows[head], rows[head]) < 0.5) head++;
        if (head == height) return false;
        while (foot < height - head && Difference(lastRows[height - 1 - foot], rows[height - 1 - foot]) < 0.5) foot++;
        // Plain rows next to the moving part look fixed but may well have scrolled, so if it does not work out they are left open.
        int step = FindStep(rows, head, foot, expected);
        if (step <= 0)
        {
            while (head > 0 && IsPlain(rows[head - 1])) head--;
            while (foot > 0 && IsPlain(rows[height - foot])) foot--;
            step = FindStep(rows, head, foot, expected);
        }
        if (step <= 0) return false;

        // The page so far ends with the old footer; new rows go in its place and the footer follows again.
        int keep = Math.Max(foot, footer), from = height - keep - step;
        if (from < head) return false;
        page.RemoveRange(page.Count - keep * width, keep * width);
        page.AddRange(new ArraySegment<int>(pixels, from * width, (height - from) * width));
        (last, lastRows, footer, usualStep, LastStep) = (pixels, rows, keep, step, step);
        return true;
    }

    /// <summary>How far the part between header and footer moved up; 0 when unclear.</summary>
    int FindStep(float[][] rows, int head, int foot, int expected)
    {
        int end = height - foot, area = end - head, least = Math.Max(8, area / 8);
        var scores = new double[Math.Max(1, area - least + 1)];
        Array.Fill(scores, double.MaxValue);
        int found = 0;
        for (int step = 1; step < scores.Length; step++)
        {
            var (telling, score) = Compare(rows, head, end, step);
            if (telling < least / 2) continue;
            scores[step] = score;
            // Repeating content fits at several distances; then the wheel's usual distance is the right one.
            if (score < scores[found] - 0.05 || (score < scores[found] + 0.05 && Math.Abs(step - usualStep) < Math.Abs(found - usualStep))) found = step;
        }
        double others = scores.Where((_, i) => Math.Abs(i - found) > 3).DefaultIfEmpty(double.MaxValue).Min();
        if (found > 0 && (scores[found] <= Sure || (scores[found] <= Likely && scores[found] < others * 0.75))) return found;
        // Nothing but blank space overlaps: go by the wheel's distance if that fits.
        return expected > 0 && expected <= area - least && Compare(rows, head, end, expected) is var (rest, fit) && rest < least / 2 && fit <= Likely ? expected : 0;
    }

    /// <summary>Compares the overlap at a distance: how many rows say something, and their average difference.</summary>
    (int Telling, double Score) Compare(float[][] rows, int head, int end, int step)
    {
        double sum = 0;
        int telling = 0;
        for (int y = head; y < end - step; y++)
        {
            double difference = Difference(rows[y], lastRows[y + step]);
            // Empty rows match anywhere, so they say nothing about the distance.
            if (difference < 1 && IsPlain(rows[y])) continue;
            telling++;
            // One wild row, such as a blinking caret or an advert, must not spoil a good match.
            sum += Math.Min(40, difference);
        }
        return (telling, telling == 0 ? 0 : sum / telling);
    }
}

/// <summary>Scrolls a screen area down and collects the pictures. A small note tells how to stop.</summary>
static class ScrollCapture
{
    /// <summary>Returns the long picture. It ends at the bottom of the page, at the size limit, or when the user moves the mouse.</summary>
    public static async Task<BitmapSource> Run(Int32Rect area)
    {
        var note = MakeNote(area, out var text);
        var home = Forms.Cursor.Position;
        var spot = new System.Drawing.Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        try
        {
            note.Show();
            Forms.Cursor.Position = spot;
            await Task.Delay(300);
            var stitcher = new Stitcher(Native.GrabScreen(area), (int)(24 * Native.ScaleAt(spot.X, spot.Y)));
            int notches = 1;
            double perNotch = 0;
            for (int stuck = 0; stuck < 2 && stitcher.Height < PaintDocument.MaxSide - area.Height;)
            {
                if (Moved(spot)) break;
                Native.Wheel(-notches);
                var next = await Settled(area);
                if (Moved(spot)) break;
                if (stitcher.Add(next, (int)Math.Round(perNotch * notches)))
                {
                    stuck = 0;
                    perNotch = (double)stitcher.LastStep / notches;
                    text.Text = T("{0} px captured. Move the mouse to stop.", stitcher.Height);
                    // As far as possible per step while half of the area still overlaps.
                    notches = Math.Clamp((int)(area.Height * 0.5 / perNotch), 1, 10);
                }
                else
                {
                    stuck++;
                    notches = 1;
                }
            }
            return stitcher.Result;
        }
        finally
        {
            note.Close();
            // Put the pointer back, unless the user has it.
            if (!Moved(spot)) Forms.Cursor.Position = home;
        }
    }

    static bool Moved(System.Drawing.Point from) => Forms.Cursor.Position is var now && Math.Abs(now.X - from.X) + Math.Abs(now.Y - from.Y) > 6;

    /// <summary>Waits until smooth scrolling and late loading have calmed down.</summary>
    static async Task<BitmapSource> Settled(Int32Rect area)
    {
        await Task.Delay(120);
        var image = Native.GrabScreen(area);
        for (int tries = 0; tries < 15; tries++)
        {
            await Task.Delay(80);
            var again = Native.GrabScreen(area);
            bool same = Imaging.Pixels(image).AsSpan().SequenceEqual(Imaging.Pixels(again));
            image = again;
            if (same) break;
        }
        return image;
    }

    static Window MakeNote(Int32Rect area, out TextBlock text)
    {
        text = new TextBlock { Text = T("Scrolling… Move the mouse to stop."), FlowDirection = Lang.Current.Flow, Language = Lang.Current.Script, Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(16, 10, 16, 10), MinWidth = 280 };
        var note = new Window
        {
            Title = "SnipPro", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, ThemeMode = ThemeMode.Dark, AllowsTransparency = true, Background = Brushes.Transparent,
            Content = new Border { Style = (Style)Application.Current.FindResource("CapsuleShell"), Child = text },
        };
        note.SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(note).Handle, Native.ExcludeFromCapture);
        note.Loaded += (_, _) => RecordingWindow.PlaceUnder(note, area);
        return note;
    }
}

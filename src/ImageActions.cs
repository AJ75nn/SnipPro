using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

namespace SnipPro;

/// <summary>What can be done with a finished picture, whether it comes from the overlay or the editor.</summary>
static class ImageActions
{
    public static string OpenFilter => T("Pictures, videos and projects") + "|*.snippro;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.webp;*.heic;*.heif;" + string.Join(';', ProjectFile.VideoTypes.Select(t => "*" + t)) + "|" + T("All files") + "|*.*";
    static string SaveFilter => "PNG|*.png|" + T("SnipPro project (keeps everything editable)") + "|*.snippro|JPEG|*.jpg|Bitmap|*.bmp|GIF|*.gif|TIFF|*.tif";

    /// <summary>Clipboard format for elements, so that SnipPro gets them back as what they are and not as a picture.</summary>
    const string ElementsFormat = "SnipPro.Elements";

    /// <param name="elements">What the image shows, when that is made of elements.</param>
    public static bool Copy(BitmapSource image, PaintDocument? elements = null)
    {
        var data = new DataObject();
        data.SetImage(Imaging.OnWhite(image));
        // Programs that read the PNG version keep the transparency.
        data.SetData("PNG", new MemoryStream(Png(image)));
        if (elements != null) data.SetData(ElementsFormat, ProjectFile.Pack(elements));
        return ToClipboard(() => Clipboard.SetDataObject(data, copy: true));
    }

    public static byte[] Png(BitmapSource image)
    {
        var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(png);
        return png.ToArray();
    }

    internal static string TempFolder = Path.Combine(Path.GetTempPath(), "SnipPro pictures");

    /// <summary>Writes a picture to a file for another program, which may read it a while later. It is gone after the next start or exit.</summary>
    public static string TempFile(byte[] png)
    {
        // A folder for each, so that the file can have a plain name.
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(TempFolder, Guid.NewGuid().ToString("N"))).FullName, DefaultName() + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }

    /// <summary>Deletes the pictures that were handed to other programs, except those still being read.</summary>
    public static void DeleteTempFiles()
    {
        if (!Directory.Exists(TempFolder)) return;
        foreach (var folder in Directory.EnumerateDirectories(TempFolder)) DeleteTemp(folder);
    }

    public static void DeleteTemp(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static bool ToClipboard(Action write)
    {
        try { write(); return true; }
        catch (ExternalException)
        {
            Message.Show(T("Another program is using the clipboard. Try again in a moment."), MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>Elements copied in SnipPro, or null.</summary>
    public static IReadOnlyList<Layer>? PasteElements()
    {
        try { return Clipboard.GetData(ElementsFormat) is MemoryStream data && ProjectFile.Unpack(data).Layers is var layers && layers.All(l => l.Mark != null) ? layers : null; }
        catch (Exception e) when (e is ExternalException or InvalidDataException) { return null; }
    }

    public static string? PasteText()
    {
        try { return Clipboard.GetText().Replace("\r\n", "\n").Trim() is { Length: > 0 } text ? text : null; }
        catch (ExternalException) { return null; }
    }

    public static BitmapSource? Paste()
    {
        try
        {
            if (Clipboard.GetData("PNG") is MemoryStream png)
                return Imaging.Normalize(BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            // Plain clipboard bitmaps often carry a meaningless all-zero alpha channel, so drop it.
            return Clipboard.GetImage() is { } image ? Imaging.Normalize(new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0)) : null;
        }
        catch (Exception e) when (e is ExternalException or NotSupportedException or FileFormatException) { return null; }
    }

    /// <summary>Asks where to save. Returns the path, or null when cancelled or failed.</summary>
    public static string? SaveAs(PaintDocument picture, Window? owner = null, string? path = null)
    {
        var dialog = new SaveFileDialog
        {
            Filter = SaveFilter, DefaultExt = ".png", FileName = path == null ? DefaultName() : Path.GetFileNameWithoutExtension(path),
            DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (ProjectFile.Is(path)) dialog.FilterIndex = 2;
        return (owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true && SaveTo(picture, dialog.FileName, owner) ? dialog.FileName : null;
    }

    public static bool SaveTo(PaintDocument picture, string path, Window? owner = null)
    {
        var here = (path.ToUpperInvariant(), picture.CoverCount);
        bool keep = false;
        if (ProjectFile.Is(path) && picture.KeepsHidden != here && picture.HidesContent)
            switch (Message.Ask(owner, T("This project still holds what lies under the redacted areas. Anyone who opens it can move them away."), MessageBoxImage.Warning, T("Make permanent"), T("Keep editable"), T("Cancel")))
            {
                case 0: picture.MakePermanent(); break;
                case 1: keep = true; break;
                default: return false;
            }
        try
        {
            if (ProjectFile.Is(path)) ProjectFile.Save(picture, path);
            else Imaging.Save(picture.Flatten(), path);
            if (keep) picture.KeepsHidden = here;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ExternalException)
        {
            Message.Show($"{T("Could not save the picture.")}\n\n{e.Message}", MessageBoxImage.Error);
            return false;
        }
    }

    public static string DefaultName() => Dated("Snip");

    public static bool Print(BitmapSource image)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return false;
        const double margin = 36;
        double width = dialog.PrintableAreaWidth - 2 * margin, height = dialog.PrintableAreaHeight - 2 * margin;
        double scale = Math.Min(1, Math.Min(width / image.PixelWidth, height / image.PixelHeight));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawImage(image, new Rect(margin, margin, image.PixelWidth * scale, image.PixelHeight * scale));
        dialog.PrintVisual(visual, "SnipPro");
        return true;
    }

    /// <summary>
    /// Opens Google Lens with the picture ready on the clipboard. The user pastes it there, so nothing leaves the PC on its own.
    /// </summary>
    public static bool SearchWeb(BitmapSource image)
    {
        if (!Copy(image)) return false;
        Process.Start(new ProcessStartInfo("https://lens.google.com/") { UseShellExecute = true });
        return true;
    }

    /// <summary>Opens the Windows share sheet.</summary>
    public static async Task Share(BitmapSource image, Window owner)
    {
        var file = await StorageFile.GetFileFromPathAsync(TempFile(Png(image)));
        var hwnd = new WindowInteropHelper(owner).Handle;
        var manager = DataTransferManagerInterop.GetForWindow(hwnd);
        void Fill(DataTransferManager sender, DataRequestedEventArgs e)
        {
            manager.DataRequested -= Fill;
            e.Request.Data.Properties.Title = T("Snip");
            e.Request.Data.SetStorageItems([file]);
            e.Request.Data.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
        }
        manager.DataRequested += Fill;
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    /// <summary>Reads the text in a picture with the OCR engine built into Windows. Null when no OCR language is installed.</summary>
    public static async Task<string?> ReadText(BitmapSource image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(e => e != null);
        if (engine == null) return null;
        // Small screen text is read far better enlarged; the engine also refuses pictures over its size limit.
        double longest = Math.Max(image.PixelWidth, image.PixelHeight);
        double scale = Math.Min(2, OcrEngine.MaxImageDimension / longest);
        var big = Imaging.OnWhite(Imaging.Scale(image, Math.Max(1, (int)(image.PixelWidth * scale)), Math.Max(1, (int)(image.PixelHeight * scale))));
        var bytes = new byte[big.PixelWidth * big.PixelHeight * 4];
        big.CopyPixels(bytes, big.PixelWidth * 4, 0);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, big.PixelWidth, big.PixelHeight, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }

    /// <summary>Reads the text and shows it in a small window where it can be edited and copied.</summary>
    /// <param name="owner">A pin, which would otherwise cover the window with the text.</param>
    public static async Task ShowText(BitmapSource image, Window? owner = null)
    {
        string? text = await ReadText(image);
        if (string.IsNullOrWhiteSpace(text))
        {
            Message.Show(text == null ? T("Windows has no text-recognition language installed. Add one in Settings, Time & language, Language & region.")
                : T("No text found in this picture."), MessageBoxImage.Information, owner);
            return;
        }
        var box = new TextBox { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, FlowDirection = IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        var copy = new Button { Content = T("Copy text"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), IsDefault = true };
        DockPanel.SetDock(copy, Dock.Bottom);
        var window = new Window
        {
            Owner = owner, Title = T("Text in picture"), Width = 480, Height = 360, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new DockPanel { Margin = new Thickness(16), FlowDirection = Lang.Current.Flow, Children = { copy, box } },
        };
        copy.Click += (_, _) => { if (ToClipboard(() => Clipboard.SetDataObject(box.Text, true))) window.Close(); };
        window.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) window.Close(); };
        window.Show();
        window.Activate();
    }
}

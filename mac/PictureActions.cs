using System.Diagnostics;
using System.Windows.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipPro;

static class PictureActions
{
    public static Window Pin(BitmapSource image)
    {
        var pin = new Window
        {
            Title = "SnipPro", Width = Math.Clamp(image.PixelWidth,160,640), Height = Math.Clamp(image.PixelHeight+46,120,520),
            MinWidth = 150, MinHeight = 110, Topmost = true, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        actions.Children.AddRange([
            Ui.Button("copy",T("Copy"),async () => await ImageActions.Copy(pin,image)),
            Ui.Button("save",T("Save"),async () => await ImageActions.SaveAs(pin,new PaintDocument(image))),
            Ui.Button("close",T("Close"),pin.Close)
        ]);
        DockPanel.SetDock(actions,Dock.Bottom);
        var view = new Image { Source = image.Native, Stretch = Stretch.Uniform };
        view.PointerPressed += (_,e) => { if (e.GetCurrentPoint(view).Properties.IsLeftButtonPressed) pin.BeginMoveDrag(e); };
        pin.KeyDown += (_,e) => { if (e.Key == Key.Escape) pin.Close(); };
        pin.Content = new DockPanel { Children = { actions,view } };
        pin.Show();
        return pin;
    }

    internal static async Task<string> Recognize(BitmapSource image)
    {
        using var bytes = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(bytes);
        bytes.Position = 0;
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"SnipProVision"))
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            await bytes.CopyToAsync(process.StandardInput.BaseStream,timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) throw new IOException(await error);
            return (await output).Trim();
        }
        finally { if (!process.HasExited) process.Kill(); }
    }

    public static async void Read(BitmapSource image)
    {
        var window = new Window { Title = T("Get text from picture"), Width = 540, Height = 340, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var result = new TextBox { Text = "…", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FlowDirection = Flow };
        var copy = Settings.ActionButton("Copy",async () => await window.Clipboard!.SetTextAsync(result.Text ?? ""),true);
        copy.IsEnabled = false;
        DockPanel.SetDock(copy,Dock.Bottom);
        window.Content = new DockPanel { Margin = new(14), Children = { copy,result } };
        window.Show();
        try
        {
            string text = await Recognize(image);
            result.Text = text.Length == 0 ? T("No text found in this picture.") : text;
            copy.IsEnabled = text.Length != 0;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { result.Text = T("Something went wrong: {0}",e.Message); }
    }
}

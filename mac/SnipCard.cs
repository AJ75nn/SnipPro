using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SnipPro;

sealed class SnipCard : Window
{
    public SnipCard(PaintDocument original, Action edit)
    {
        var picture = new PaintDocument(original.Width, original.Height, original.Layers, guides: original.Guides);
        var image = picture.Flatten();
        WindowDecorations = WindowDecorations.None;
        Width = 260; Height = 186; ShowActivated = false; ShowInTaskbar = false; Topmost = true; CanResize = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 8 };
        buttons.Children.AddRange([
            Ui.Button("copy", T("Copy"), async () => { await ImageActions.Copy(this, image); Close(); }),
            Ui.Button("save", T("Save"), async () =>
            {
                timer.Stop();
                if (await ImageActions.SaveAs(this, picture) != null) Close();
                else timer.Start();
            }),
            Ui.Button("open", T("Open in editor"), () => { Close(); edit(); }),
            Ui.Button("close", T("Close"), Close)
        ]);
        Content = Ui.Bar(new StackPanel { Spacing = 6, Children =
        {
            new Image { Source = image.Native, Height = 128, Stretch = Stretch.Uniform },
            buttons
        } });
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
                Position = new(screen.WorkingArea.Right - (int)(276 * RenderScaling), screen.WorkingArea.Bottom - (int)(202 * RenderScaling));
            timer.Start();
        };
        PointerEntered += (_, _) => { timer.Stop(); Opacity = 1; };
        PointerExited += (_, _) => { timer.Interval = TimeSpan.FromSeconds(6); timer.Start(); };
        timer.Tick += (_, _) =>
        {
            if (Preferences.Current.ReduceMotion || Opacity <= .15) { Close(); return; }
            timer.Interval = TimeSpan.FromMilliseconds(30);
            Opacity -= .14;
        };
        Closed += (_, _) => timer.Stop();
    }
}

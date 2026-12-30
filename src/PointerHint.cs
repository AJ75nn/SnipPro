using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace SnipPro;

sealed class PointerHint
{
    readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 14, FlowDirection = FlowDirection.LeftToRight };
    readonly Popup popup = new() { Placement = PlacementMode.RelativePoint, AllowsTransparency = true, IsHitTestVisible = false };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(950) };

    public PointerHint()
    {
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 4, 9, 4), Child = label
        };
        timer.Tick += (_, _) => Hide();
    }

    public void Show(UIElement target, Point at, string text, Color? sample = null)
    {
        timer.Stop();
        label.Text = text;
        ((Border)popup.Child).BorderBrush = sample is Color c ? new SolidColorBrush(c) : Brushes.White;
        popup.PlacementTarget = target;
        popup.HorizontalOffset = at.X + 18;
        popup.VerticalOffset = at.Y + 20;
        popup.IsOpen = true;
        if (sample == null) timer.Start();
    }

    public void Hide()
    {
        timer.Stop();
        popup.IsOpen = false;
    }
}

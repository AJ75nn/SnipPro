using System.Windows;

namespace SnipPro;

/// <summary>
/// The size of the icon on a button. The button's own font must stay a text font: its tooltip and menu take that over,
/// and the icon font has no letters.
/// </summary>
static class Glyph
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached("Size", typeof(double), typeof(Glyph), new PropertyMetadata(16.0));
    public static double GetSize(DependencyObject button) => (double)button.GetValue(SizeProperty);
    public static void SetSize(DependencyObject button, double value) => button.SetValue(SizeProperty, value);
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SnipPro;

sealed partial class ResizeDialog : Window
{
    readonly int oldWidth, oldHeight;
    bool syncing;

    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }
    /// <summary>True to scale the picture, false to only change the paper around it.</summary>
    public bool Stretch => StretchBox.IsChecked == true;

    public ResizeDialog(int width, int height)
    {
        (oldWidth, oldHeight) = (width, height);
        InitializeComponent();
        foreach (Button preset in Presets.Children) preset.Content = Percent(ShareOf(preset));
        Show(width, height);
        Loaded += (_, _) => { WidthBox.Focus(); WidthBox.SelectAll(); };
    }

    void Show(int width, int height)
    {
        syncing = true;
        WidthBox.Text = Math.Max(1, width).ToString();
        HeightBox.Text = Math.Max(1, height).ToString();
        syncing = false;
        Check();
    }

    void Size_Changed(object sender, TextChangedEventArgs e)
    {
        if (syncing || !IsInitialized) return;
        if (RatioBox.IsChecked == true && Whole(((TextBox)sender).Text) is > 0 and <= PaintDocument.MaxSide and var typed)
        {
            syncing = true;
            if (sender == WidthBox) HeightBox.Text = Math.Max(1, (int)Math.Round((double)typed * oldHeight / oldWidth)).ToString();
            else WidthBox.Text = Math.Max(1, (int)Math.Round((double)typed * oldWidth / oldHeight)).ToString();
            syncing = false;
        }
        Check();
    }

    void Check()
    {
        bool ok = Whole(WidthBox.Text) is > 0 and <= PaintDocument.MaxSide && Whole(HeightBox.Text) is > 0 and <= PaintDocument.MaxSide;
        Problem.Text = ok ? "" : T("Enter whole numbers from 1 to {0}.", PaintDocument.MaxSide);
        OkButton.IsEnabled = ok;
    }

    // Paper is usually changed on one side only.
    void Mode_Click(object sender, RoutedEventArgs e) => RatioBox.IsChecked = Stretch;

    static double ShareOf(Button preset) => double.Parse((string)preset.Tag, CultureInfo.InvariantCulture);

    void Preset_Click(object sender, RoutedEventArgs e)
    {
        double by = ShareOf((Button)e.OriginalSource);
        Show((int)Math.Round(oldWidth * by), (int)Math.Round(oldHeight * by));
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        (PixelWidth, PixelHeight) = (Whole(WidthBox.Text)!.Value, Whole(HeightBox.Text)!.Value);
        DialogResult = true;
    }
}

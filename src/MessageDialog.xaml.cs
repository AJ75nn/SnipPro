using System.Media;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>Tells or asks the user something in a window that looks like the rest of the app.</summary>
static class Message
{
    public static void Show(string text, MessageBoxImage icon, Window? owner = null) => Ask(owner, text, icon, T("OK"));

    /// <summary>Returns the index of the pressed button, or -1 when the box was closed.</summary>
    public static int Ask(Window? owner, string text, MessageBoxImage icon, params string[] buttons)
    {
        var dialog = new MessageDialog(text, icon, buttons);
        Open(dialog, owner ?? Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive));
        return dialog.Pressed;
    }

    /// <summary>
    /// Shows a dialog in the middle of its owner. The windows on top of all others can span several monitors or lie at an edge,
    /// so over those, or without an owner, it comes in the middle of the monitor with the pointer.
    /// </summary>
    internal static bool? Open(Window dialog, Window? owner)
    {
        // A pin or a card may be gone by the time there is something to tell.
        if (owner is { IsLoaded: true })
        {
            dialog.Owner = owner;
            dialog.Topmost = owner.Topmost;
            if (owner.ThemeMode != ThemeMode.None) dialog.ThemeMode = owner.ThemeMode;
        }
        dialog.ShowInTaskbar = dialog.Owner == null;
        if (dialog.Owner is { Topmost: false }) dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        else dialog.Loaded += (_, _) =>
        {
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            // Coming to a monitor with another scaling, the window changes its size, and the middle has to be found again.
            for (int i = 0; i < 2; i++)
            {
                var size = Native.Bounds(dialog);
                Native.Place(dialog, new Int32Rect(screen.X + (screen.Width - size.Width) / 2, screen.Y + (screen.Height - size.Height) / 2, size.Width, size.Height));
            }
        };
        return dialog.ShowDialog();
    }
}

/// <summary>The window of <see cref="Message"/>.</summary>
sealed partial class MessageDialog : Window
{
    /// <summary>The index of the pressed button, or -1 when there was none.</summary>
    public int Pressed { get; private set; } = -1;

    public MessageDialog(string text, MessageBoxImage icon, params string[] buttons)
    {
        InitializeComponent();
        Words.Text = text;
        // Screen readers say the name of a window when it opens, but not the text in it.
        AutomationProperties.SetName(this, text);
        var (sign, color, sound) = icon switch
        {
            MessageBoxImage.Error => ("\uE783", "SystemFillColorCriticalBrush", SystemSounds.Hand),
            MessageBoxImage.Warning => ("\uE7BA", "SystemFillColorCautionBrush", SystemSounds.Exclamation),
            MessageBoxImage.Information => ("\uE946", "AccentFillColorDefaultBrush", SystemSounds.Asterisk),
            _ => ("", "", null),
        };
        if (sign != "")
        {
            (Sign.Text, Sign.Visibility) = (sign, Visibility.Visible);
            Sign.SetResourceReference(TextBlock.ForegroundProperty, color);
        }
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { Content = buttons[i], MinWidth = 90, Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), IsDefault = i == 0 };
            if (i == 0) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
            button.Click += (_, _) => { Pressed = index; Close(); };
            Buttons.Children.Add(button);
        }
        Loaded += (_, _) => { sound?.Play(); Buttons.Children[0].Focus(); };
    }

    // No button is the one for Esc, because the last one may delete something.
    void Key_Down(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}

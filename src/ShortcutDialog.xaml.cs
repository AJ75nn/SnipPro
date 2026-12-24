using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;

namespace SnipPro;

/// <summary>Lets the user press the keys that start a snip.</summary>
sealed partial class ShortcutDialog : Window
{
    readonly Func<Shortcut, bool> use;
    Shortcut? keys;
    ModifierKeys held;

    /// <param name="use">Switches to other keys. Returns false when they are taken.</param>
    public ShortcutDialog(Shortcut? current, Func<Shortcut, bool> use)
    {
        this.use = use;
        InitializeComponent();
        if (current is { } known) Show(known); else SaveButton.IsEnabled = false;
        Loaded += (_, _) => Field.Focus();
    }

    /// <summary>Shows keys that were pressed. The ones that start a snip now never arrive here as keys, so the app passes them on.</summary>
    public void Show(Shortcut pressed)
    {
        keys = pressed;
        KeysText.Text = Keys(pressed.ToString());
        UIElementAutomationPeer.CreatePeerForElement(KeysText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        Problem.Text = pressed.IsSpare ? "" : T("Other programs need these keys. Add Ctrl, Alt or Shift.");
        SaveButton.IsEnabled = pressed.IsSpare;
    }

    void Key_Down(object sender, KeyEventArgs e)
    {
        held = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Enter, Esc, Tab and Alt+F4 do what they do in every dialog.
        if (Shortcut.NameOf(key) == null || (held, key) == (ModifierKeys.Alt, Key.F4)) return;
        e.Handled = true;
        Show(new(held, key));
    }

    /// <summary>Of PrtScn, Windows only reports the release. The other key may have been released before.</summary>
    void Key_Up(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.System ? e.SystemKey : e.Key) != Key.Snapshot || held == ModifierKeys.None) return;
        e.Handled = true;
        Show(new(held, Key.Snapshot));
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (use(keys!.Value)) DialogResult = true;
        else Problem.Text = T("Windows or another program already uses {0}. Choose other keys.", Keys(keys.Value.ToString()));
    }
}

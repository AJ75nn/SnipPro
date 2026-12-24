using System.Numerics;
using System.Windows.Input;

namespace SnipPro;

/// <summary>Keys that start a snip from anywhere.</summary>
readonly record struct Shortcut(ModifierKeys Modifiers, Key Key)
{
    public static readonly Shortcut PrintScreen = new(ModifierKeys.None, Key.Snapshot);

    /// <summary>Until the user chooses one, the first of these that no other program has.</summary>
    public static readonly Shortcut[] Defaults = [PrintScreen, new(ModifierKeys.Control, Key.Snapshot), new(ModifierKeys.Control | ModifierKeys.Shift, Key.Snapshot)];

    static readonly (string Name, ModifierKeys Key)[] Held = [("Win", ModifierKeys.Windows), ("Ctrl", ModifierKeys.Control), ("Alt", ModifierKeys.Alt), ("Shift", ModifierKeys.Shift)];

    /// <summary>The English name of a key that can be part of a shortcut, or null.</summary>
    public static string? NameOf(Key key) => key switch
    {
        Key.Snapshot => "PrtScn",
        >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(),
        (>= Key.A and <= Key.Z) or (>= Key.F1 and <= Key.F24) or Key.Pause => key.ToString(),
        _ => null,
    };

    /// <summary>"Ctrl+Shift+S", as <see cref="Lang.Keys"/> and the settings want it.</summary>
    public override string ToString() { var held = Modifiers; return string.Join('+', Held.Where(h => held.HasFlag(h.Key)).Select(h => h.Name).Append(NameOf(Key))); }

    public static Shortcut? Parse(string? text)
    {
        if (text?.Split('+') is not [.. var held, var last]) return null;
        var key = Enum.GetValues<Key>().FirstOrDefault(k => NameOf(k) == last);
        if (key == Key.None || held.Any(name => Held.All(h => h.Name != name))) return null;
        var keys = new Shortcut(Held.Where(h => held.Contains(h.Name)).Aggregate(ModifierKeys.None, (all, h) => all | h.Key), key);
        return keys.IsSpare ? keys : null;
    }

    /// <summary>Whether other programs can do without these keys. They no longer get them, so S or Ctrl+C would be a bad choice.</summary>
    public bool IsSpare => Key is >= Key.F1 and <= Key.F24 or Key.Snapshot or Key.Pause
        ? this != new Shortcut(ModifierKeys.Alt, Key.F4)
        : Modifiers.HasFlag(ModifierKeys.Windows) || BitOperations.PopCount((uint)Modifiers) > 1;

    /// <summary>False when Windows or another program has these keys.</summary>
    public bool Register(int id) => Native.RegisterHotKey(0, id, (uint)Modifiers | Native.ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key));
}

global using static SnipPro.Lang;
global using Cursor = Avalonia.Input.Cursor;
global using FlowDirection = Avalonia.Media.FlowDirection;
global using GeometryCombineMode = Avalonia.Media.GeometryCombineMode;
global using Matrix = Avalonia.Matrix;
global using PenLineCap = Avalonia.Media.PenLineCap;
global using PenLineJoin = Avalonia.Media.PenLineJoin;
using System.Globalization;
using System.Text.Json;

namespace SnipPro;

/// <summary>The texts of the Windows app, from the same files. They follow the language of the Mac.</summary>
static class Lang
{
    static Dictionary<string, string> texts = [];

    public static bool RightToLeft { get; private set; }
    public static string Code { get; private set; } = "en";
    public static FlowDirection Flow => RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>An unknown language gives English.</summary>
    public static void Use(string code)
    {
        Code = code;
        using var file = typeof(Lang).Assembly.GetManifestResourceStream($"SnipPro.Languages.{code}.json");
        texts = file == null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
        RightToLeft = file != null && code is "ar" or "fa";
    }

    public static string T(string text) => texts.GetValueOrDefault(text, text);
    public static string T(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, T(text), values);

    /// <summary>A text with its shortcuts, which are separated by "|". They fill the places {0}, {1}… or follow in brackets when the text has none.</summary>
    public static string Tip(string text, string keys = "")
    {
        if (keys == "") return T(text);
        var names = keys.Split('|').Select(Keys).ToArray();
        return text.Contains("{0}") ? T(text, names) : $"{T(text)} ({names[0]})";
    }

    /// <summary>"Ctrl+Shift+S" the way a Mac writes it: ⇧⌘S. Ctrl stands for the command key.</summary>
    public static string Keys(string keys)
    {
        var parts = keys.Split('+');
        string text = (parts.Contains("Shift") ? "⇧" : "") + (parts.Contains("Ctrl") ? "⌘" : "") + (parts[^1] == "Enter" ? "↩" : T(parts[^1]));
        return RightToLeft ? $"\u200E{text}\u200E" : text;
    }

    /// <summary>Whether a text reads from right to left, judged by its first letter.</summary>
    public static bool IsRightToLeft(string text) => text.FirstOrDefault(char.IsLetter) is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFEFC');

    /// <summary>A file name such as "Snip 2026-01-31 154500".</summary>
    public static string Dated(string name) => string.Create(CultureInfo.InvariantCulture, $"{T(name)} {DateTime.Now:yyyy-MM-dd HHmmss}");
}

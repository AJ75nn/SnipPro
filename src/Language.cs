global using static SnipPro.Lang;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SnipPro;

/// <summary>
/// The language of the app. The English texts in the code are the keys, and each file in Languages holds their translations.
/// Texts bound through <see cref="Bind"/> or {local:T} change at once when another language is picked.
/// </summary>
sealed class Lang : INotifyPropertyChanged
{
    internal static string SettingsKey = @"HKEY_CURRENT_USER\Software\SnipPro";

    // The mark after the bracket keeps it in place in a right-to-left menu.
    public static readonly (string Code, string Name)[] All =
    [
        ("en", "English"), ("ar", "العربية"), ("de", "Deutsch"), ("es", "Español"), ("fa", "فارسی"), ("fr", "Français"), ("hi", "हिन्दी"),
        ("it", "Italiano"), ("ja", "日本語"), ("ko", "한국어"), ("pt", "Português (Brasil)\u200E"), ("ru", "Русский"), ("tr", "Türkçe"), ("zh", "简体中文"),
    ];

    public static Lang Current { get; } = new();

    Dictionary<string, string> texts = [];

    static Lang()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((sender, _) => Prepare((ContextMenu)sender)));
        // This arrives late, when the menu may already be open again somewhere else.
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((sender, _) => { if (sender is ContextMenu { IsOpen: false } menu) menu.LayoutTransform = Transform.Identity; }));
        // The theme justifies tooltips, which leaves wide gaps between a few words.
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((sender, _) => ((ToolTip)sender).SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Left)));
    }

    static void Prepare(ContextMenu menu)
    {
        // Windows makes the right-click menu of text boxes only once, so its texts have to be read again.
        foreach (var item in menu.Items.OfType<MenuItem>()) item.CoerceValue(HeaderedItemsControl.HeaderProperty);
        // A menu takes over the font of what was clicked, which can be large or a symbol font when text is typed on a picture.
        if (menu.PlacementTarget is not { } target || Window.GetWindow(target) is not { } window) return;
        foreach (var font in new[] { Control.FontFamilyProperty, Control.FontSizeProperty, Control.FontWeightProperty, Control.FontStyleProperty }) menu.SetValue(font, window.GetValue(font));
        // Its final height is only known after it was placed on the screen and drawn there.
        menu.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Shrink(menu));
    }

    /// <summary>What a menu adds above and below its items.</summary>
    const double Edges = 8;

    /// <summary>In the middle of the screen a long menu fits neither below nor above, and Windows cuts off its end. It is drawn a little smaller then.</summary>
    static void Shrink(ContextMenu menu)
    {
        // Not where the last item is, because the menu is still sliding open.
        double needed = menu.Items.OfType<FrameworkElement>().Sum(i => i.DesiredSize.Height) + Edges;
        if (menu.IsOpen && needed > menu.ActualHeight + 1) menu.LayoutTransform = new ScaleTransform(menu.ActualHeight / needed, menu.ActualHeight / needed);
    }

    /// <summary>Lets code refresh the texts it has put together itself.</summary>
    public static event Action? Changed;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Code { get; private set; } = "en";
    public bool RightToLeft => Code is "ar" or "fa";
    public FlowDirection Flow => RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    /// <summary>Chinese, Japanese and Korean share characters that each of them draws differently, so the font has to know.</summary>
    public XmlLanguage Script => XmlLanguage.GetLanguage(Code is "ja" or "ko" ? Code : Code == "zh" ? "zh-Hans" : "en-US");

    /// <summary>The language the user picked, or null to follow Windows.</summary>
    public static string? Choice
    {
        get => Registry.GetValue(SettingsKey, "Language", null) as string is { Length: > 0 } code ? code : null;
        set
        {
            Registry.SetValue(SettingsKey, "Language", value ?? "");
            UseChoice();
        }
    }

    /// <summary>What a language menu offers.</summary>
    public static IEnumerable<(string? Code, string Name)> Choices => All.Select(l => ((string?)l.Code, l.Name)).Prepend((null, T("Same as Windows")));

    public static void UseChoice() => Use(Choice ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <summary>Switches the texts without remembering the choice. An unknown language gives English.</summary>
    public static void Use(string code)
    {
        if (All.All(l => l.Code != code)) code = "en";
        Use(code, code == "en" ? [] : Load(code));
    }

    internal static void Use(string code, Dictionary<string, string> texts)
    {
        (Current.Code, Current.texts) = (code, texts);
        // The right-click menu of text boxes takes its texts from here.
        (ApplicationCommands.Cut.Text, ApplicationCommands.Copy.Text, ApplicationCommands.Paste.Text) = (T("Cut"), T("Copy"), T("Paste"));
        Current.PropertyChanged?.Invoke(Current, new(null));
        Changed?.Invoke();
    }

    internal static Dictionary<string, string> Load(string code)
    {
        using var stream = typeof(Lang).Assembly.GetManifestResourceStream($"SnipPro.Languages.{code}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    // ---- Texts ---------------------------------------------------------------------------------------------------

    public static string T(string text) => Current.texts.GetValueOrDefault(text, text);

    public static string T(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, T(text), values);

    /// <summary>
    /// A text with its shortcuts, which are separated by "|". They fill the places {0}, {1}… or follow in brackets when the text has none.
    /// </summary>
    public static string Tip(string text, string keys)
    {
        if (keys == "") return T(text);
        var names = keys.Split('|').Select(Keys).ToArray();
        if (text == "") return names[0];
        return text.Contains("{0}") ? T(text, names) : $"{T(text)} ({names[0]})";
    }

    /// <summary>"Ctrl+Shift+S" with the key names as printed on the keyboards of this language.</summary>
    public static string Keys(string keys) => Ltr(string.Join('+', keys.Split('+').Select(T)));

    /// <summary>Keeps sizes, shortcuts and colour codes in order inside a right-to-left text.</summary>
    public static string Ltr(string text) => Current.RightToLeft ? $"\u200E{text}\u200E" : text;

    /// <summary>A typed whole number, also in Persian, Arabic or Hindi digits, or null.</summary>
    public static int? Whole(string text) => int.TryParse(string.Concat(text.Select(c => char.IsDigit(c) ? (char)('0' + char.GetNumericValue(c)) : c)), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : null;

    public static string Percent(double part) => part.ToString("P0", CultureInfo.GetCultureInfo(Current.Code));

    /// <summary>Whether a text reads from right to left, judged by its first letter.</summary>
    public static bool IsRightToLeft(string text) => text.FirstOrDefault(char.IsLetter) is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFEFC');

    /// <summary>A file name such as "Snip 2026-01-31 154500".</summary>
    public static string Dated(string name) => string.Create(CultureInfo.InvariantCulture, $"{T(name)} {DateTime.Now:yyyy-MM-dd HHmmss}");

    /// <summary>
    /// The name of a layer for the layer list. Documents hold the English names, so a project looks right in every language.
    /// </summary>
    public static string NameOf(Layer layer)
    {
        if (layer.Named || layer.Mark is { IsText: true }) return layer.Name;
        var (name, number) = Split(layer.Name);
        return (layer.Mark is { IsNumber: true } && name.StartsWith("Dot ") ? T("Dot {0}", name[4..]) : T(name)) + number;
    }

    /// <summary>The name of a group for the layer list.</summary>
    public static string NameOf(string group) => Split(group) is ("Group", var number) ? T("Group") + number : group;

    /// <summary>"Arrow (2)" is made of "Arrow" and " (2)".</summary>
    static (string Name, string Number) Split(string name) => name.LastIndexOf(" (") is > 0 and var at && name.EndsWith(')') ? (name[..at], name[at..]) : (name, "");

    public static Binding Bind(string text, string keys = "") => new(nameof(Code)) { Source = Current, Converter = new Translate(text, keys), Mode = BindingMode.OneWay };

    sealed record Translate(string Text, string Keys) : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, CultureInfo culture) => Tip(Text, Keys);
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}

/// <summary>Translated text in XAML: {local:T 'Undo', Keys=Ctrl+Z}.</summary>
sealed class TExtension(string text) : MarkupExtension
{
    public string Keys { get; set; } = "";
    public override object ProvideValue(IServiceProvider services) => Bind(text, Keys).ProvideValue(services);
}

/// <summary>A shortcut for the right side of a menu: {local:Keys 'Ctrl+Z'}.</summary>
sealed class KeysExtension(string keys) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) => Bind("", keys).ProvideValue(services);
}

/// <summary>Message boxes with buttons in the app's own language. The ones of <see cref="MessageBox"/> follow Windows.</summary>
static class Message
{
    public static void Show(string text, Forms.TaskDialogIcon icon, Window? owner = null) => Ask(owner, text, icon, T("OK"));

    /// <summary>Returns the index of the pressed button, or -1 when the box was closed.</summary>
    public static int Ask(Window? owner, string text, Forms.TaskDialogIcon? icon, params string[] buttons)
    {
        var page = new Forms.TaskDialogPage { Caption = "SnipPro", Text = text, Icon = icon, AllowCancel = true, RightToLeftLayout = Lang.Current.RightToLeft };
        foreach (var button in buttons) page.Buttons.Add(new Forms.TaskDialogButton(button));
        owner ??= Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        var pressed = Forms.TaskDialog.ShowDialog(owner == null ? 0 : new WindowInteropHelper(owner).Handle, page);
        return page.Buttons.IndexOf(pressed);
    }
}

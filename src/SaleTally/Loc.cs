using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using SaleTally.Core;

namespace SaleTally;

/// <summary>The program's language, and how it writes money and numbers.</summary>
public static partial class Loc
{
    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["USD"] = "US$", ["CAD"] = "C$", ["AUD"] = "A$", ["GBP"] = "£", ["EUR"] = "€", ["PLN"] = "zł", ["CHF"] = "CHF"
    };

    private static IReadOnlyDictionary<string, string> _texts = new Dictionary<string, string>();
    private static string _language = "en";

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
    public static string CurrencySymbol => Culture.NumberFormat.CurrencySymbol;

    public static void Use(string language, string country, string currency)
    {
        _language = language;
        _texts = Languages.Load(language);
        var culture = (CultureInfo)Languages.CultureFor(language, country).Clone();
        if (OwnCurrency(country) != currency)
            culture.NumberFormat.CurrencySymbol = Symbols.GetValueOrDefault(currency, currency);
        Culture = culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
    }

    private static string OwnCurrency(string country)
    {
        try
        {
            return new RegionInfo(country).ISOCurrencySymbol;
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    public static string T(string english) => _texts.GetValueOrDefault(english, english);
    public static string T(string english, params object[] values) => string.Format(Culture, T(english), values);
    public static string Money(decimal value) => value.ToString("C2", Culture);
    public static string WholeMoney(decimal value) => value.ToString(value == decimal.Truncate(value) ? "C0" : "C2", Culture);
    public static string Percent(decimal value) => value.ToString("0.###", Culture) + "%";

    /// <summary>A date the way the country writes it, without the weekday.</summary>
    public static string LongDate(DateTime day) =>
        day.ToString(Weekday().Replace(Culture.DateTimeFormat.LongDatePattern, "").Trim(), Culture);

    [GeneratedRegex(@"dddd,?\s*|,?\s*dddd")]
    private static partial Regex Weekday();

    /// <summary>Translates everything written in a window's XAML.</summary>
    public static void Translate(Control root)
    {
        foreach (var control in root.GetLogicalDescendants().OfType<Control>().Prepend(root))
        {
            if (AutomationProperties.GetName(control) is { Length: > 0 } name)
                AutomationProperties.SetName(control, T(name));
            switch (control)
            {
                case Window window: window.Title = T(window.Title ?? ""); break;
                case TextBlock text when !string.IsNullOrEmpty(text.Text): text.Text = T(text.Text); break;
                case TextBox box: box.PlaceholderText = T(box.PlaceholderText ?? ""); break;
                case AutoCompleteBox box: box.PlaceholderText = T(box.PlaceholderText ?? ""); break;
                case HeaderedContentControl { Header: string header } headered: headered.Header = T(header); break;
                case ContentControl { Content: string content } holder: holder.Content = T(content); break;
            }
        }
    }

    /// <summary>A country's name in the program's language, from the ICU library that is part of Windows.</summary>
    public static string CountryName(string code)
    {
        try
        {
            var buffer = new ushort[100];
            var length = GetDisplayCountry("und_" + code, _language.Replace('-', '_'), buffer, buffer.Length, out var error);
            if (error <= 0 && length is > 0 and <= 100)
                return string.Concat(buffer.Take(length).Select(c => (char)c));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Windows before 2017: English names
        }
        try
        {
            return new RegionInfo(code).EnglishName;
        }
        catch (ArgumentException)
        {
            return code;
        }
    }

    [LibraryImport("icu.dll", EntryPoint = "uloc_getDisplayCountry", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetDisplayCountry(string locale, string language, [Out] ushort[] result, int size, out int error);
}

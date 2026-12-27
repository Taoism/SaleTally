using System.Globalization;
using System.Text.Json;

namespace SaleTally.Core;

/// <summary>The languages of the program and which countries use them. English text is the key of every translation.</summary>
public static class Languages
{
    public static IReadOnlyList<string> All { get; } = ["en", "en-GB", "de", "es", "fr", "it", "nl", "pl", "pt-BR", "pt-PT"];

    private static readonly Dictionary<string, string> ByCountry = new[]
    {
        ("en-GB", "GB IE AU NZ IM JE GG GI"),
        ("de", "DE AT CH LI"),
        ("es", "ES AD MX AR CL CO PE VE EC GT CR PA DO BO PY UY SV HN NI GQ PR"),
        ("fr", "FR MC LU CI SN ML BF BJ TG NE CM GA CG CD TD CF GN DJ MG BI MA DZ TN"),
        ("it", "IT SM VA"),
        ("nl", "NL BE SR"),
        ("pl", "PL"),
        ("pt-BR", "BR"),
        ("pt-PT", "PT AO MZ CV ST GW")
    }.SelectMany(l => l.Item2.Split(' ').Select(c => (Country: c, Language: l.Item1))).ToDictionary(l => l.Country, l => l.Language);

    public static string Of(string country) => ByCountry.GetValueOrDefault(country, "en");

    /// <summary>How numbers and dates are written: the language's way in that country.</summary>
    public static CultureInfo CultureFor(string language, string country)
    {
        try
        {
            return CultureInfo.GetCultureInfo($"{language[..2]}-{country}");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("en-US");
        }
    }

    /// <summary>Translations by English text; empty for American English.</summary>
    public static IReadOnlyDictionary<string, string> Load(string language)
    {
        using var stream = typeof(Languages).Assembly.GetManifestResourceStream($"SaleTally.Core.Data.lang-{language}.json");
        return stream is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}

public static class NumberText
{
    /// <summary>Reads an amount the way people type it: "1,234.50" or "1.234,50", and a lone wrong separator as the decimal one.</summary>
    public static bool TryRead(string text, CultureInfo culture, out decimal value)
    {
        var point = culture.NumberFormat.NumberDecimalSeparator == "," ? ',' : '.';
        var other = point == ',' ? '.' : ',';
        text = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('\'' or '’')));
        var at = text.IndexOf(other);
        // "24.99" typed in Germany: thousands always come in threes, so this can only be cents
        if (at >= 0 && !text.Contains(point) && text.LastIndexOf(other) == at && text.Length - at - 1 != 3)
            point = other;
        other = point == ',' ? '.' : ',';
        text = text.Replace(other.ToString(), "").Replace(point, '.');
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }
}

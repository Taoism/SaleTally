using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SaleTally.Core;

/// <summary>
/// California publishes its rates by city and county, not by ZIP code. Census data that ships with
/// SaleTally says which cities a ZIP code covers and how many people live in each part.
/// </summary>
public static partial class CaliforniaTax
{
    public const string State = "CA";
    public const string PageUrl = "https://www.cdtfa.ca.gov/taxes-and-fees/sales-use-tax-rates.htm";

    /// <summary>Parts of a ZIP code with less than this percentage of its people don't count for the range.</summary>
    private const decimal SmallPart = 1;

    [GeneratedRegex("""href="([^"]*/(SalesTaxRates(\d{1,2})-(\d{1,2})-(\d{2})\.xlsx))["]""", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex FileLink();

    /// <summary>The rate files on the page (current and announced), oldest first, with the day each one starts.</summary>
    public static IReadOnlyList<(Uri Url, string Name, DateOnly From)> ReadPage(string html) =>
    [
        .. FileLink().Matches(html)
            .Select(m => (new Uri(new Uri(PageUrl), m.Groups[1].Value), m.Groups[2].Value,
                DateOnly.ParseExact($"{m.Groups[3].Value}/{m.Groups[4].Value}/20{m.Groups[5].Value}", "M/d/yyyy", CultureInfo.InvariantCulture)))
            .DistinctBy(f => f.Item2)
            .OrderBy(f => f.Item3)
    ];

    public static string FileKey(IEnumerable<string> names) => string.Join('+', names);

    /// <summary>Percent by city ("Sacramento") and county ("Sacramento County", outside its cities).</summary>
    public static Dictionary<string, decimal> ReadRates(Stream xlsx)
    {
        const string unincorporated = " Unincorporated Area";
        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in ReadRows(xlsx))
        {
            if (row.GetValueOrDefault('D') is not ("City" or "County") || !row.TryGetValue('A', out var name) || !row.TryGetValue('B', out var text)
                || !decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
                continue;   // headings, and counties whose rate is on their "Unincorporated Area" row
            name = name.Trim();
            if (name.EndsWith(unincorporated, StringComparison.OrdinalIgnoreCase))
                name = name[..^unincorporated.Length];
            rates[name] = decimal.Parse(Math.Round(rate * 100, 4).ToString("0.####", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
        if (rates.Count < 500 || rates.Values.Any(r => r is < 5 or > 20))
            throw new InvalidDataException("California's rate file looks different than expected.");
        return rates;
    }

    /// <param name="files">Rates and the day they start.</param>
    /// <param name="places">By ZIP code: the cities and counties in it, with the percentage of people living there.</param>
    public static StateZipTable Build(string fileKey, IEnumerable<(DateOnly From, Dictionary<string, decimal> Rates)> files,
        IReadOnlyDictionary<string, Dictionary<string, decimal>> places) =>
        new(fileKey, "census-2020", [.. files.Select(f => new ZipRates(f.From, places.ToDictionary(z => z.Key, z => RatesOf(z.Value, f.Rates))))]);

    private static decimal[] RatesOf(Dictionary<string, decimal> parts, Dictionary<string, decimal> rates)
    {
        var known = parts.Select(p => (Share: p.Value,
            Rate: rates.TryGetValue(p.Key, out var rate) ? rate : throw new InvalidDataException($"California's rate file has no {p.Key}."))).ToList();
        // the usual rate is the one most people in the ZIP code pay
        var usual = known.GroupBy(p => p.Rate).MaxBy(g => g.Sum(p => p.Share))!.Key;
        var counted = known.Where(p => p.Share >= SmallPart).Select(p => p.Rate).Append(usual).ToList();
        return [usual, counted.Min(), counted.Max()];
    }

    /// <summary>First sheet of an Excel file: cell text by column letter.</summary>
    private static List<Dictionary<char, string>> ReadRows(Stream xlsx)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var archive = new ZipArchive(xlsx, ZipArchiveMode.Read);
        var texts = Load("xl/sharedStrings.xml").Elements(ns + "si")
            .Select(si => string.Concat(si.Descendants(ns + "t").Select(t => t.Value))).ToList();
        return
        [
            .. Load("xl/worksheets/sheet1.xml").Descendants(ns + "row").Select(row => row.Elements(ns + "c")
                .Where(c => c.Element(ns + "v") is not null && c.Attribute("r") is not null)
                .GroupBy(c => c.Attribute("r")!.Value[0])
                .ToDictionary(g => g.Key, g => Text(g.First())))
        ];

        XElement Load(string name)
        {
            using var stream = (archive.GetEntry(name) ?? throw new InvalidDataException($"The Excel file has no {name}.")).Open();
            return XDocument.Load(stream).Root!;
        }

        string Text(XElement cell)
        {
            var value = cell.Element(ns + "v")!.Value;
            return cell.Attribute("t")?.Value == "s" && int.TryParse(value, out var i) && i < texts.Count ? texts[i] : value;
        }
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace SaleTally.Core;

/// <summary>
/// Reads the rate and boundary files that the Streamlined Sales Tax states publish, and boils them
/// down to one line per ZIP code. The boundary files are large (over 100 MB unpacked), so they are streamed.
/// </summary>
public static partial class StateTaxFiles
{
    public const string RatesUrl = "https://www.streamlinedsalestax.org/ratesandboundry/Rates/";
    public const string BoundariesUrl = "https://www.streamlinedsalestax.org/ratesandboundry/Boundary/";

    private const int StateType = 45;
    private const int CountyType = 0;
    private const int CityType = 1;
    // columns of a boundary record
    private const int ZipLow = 17, ExtensionLow = 18, ZipHigh = 19, ExtensionHigh = 20;
    private const int AddressZip = 15, StateColumn = 23, CountyColumn = 24, CityColumn = 25, FirstSpecial = 29;

    [GeneratedRegex(@">\s*([A-Z]{2})[RB]\d{4}Q\d[A-Z]+\d+\.(?:csv|zip)\s*<", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex FileLink();

    /// <summary>File names by state from a directory page.</summary>
    public static Dictionary<string, string> ReadListing(string html)
    {
        var files = new Dictionary<string, string>();
        foreach (Match match in FileLink().Matches(html))
            files[match.Groups[1].Value.ToUpperInvariant()] = match.Value.Trim('>', '<', ' ', '\r', '\n');
        return files;
    }

    /// <summary>First day of the quarter after <paramref name="day"/>: state files usually hold those rates already.</summary>
    public static DateOnly NextQuarter(DateOnly day) =>
        new DateOnly(day.Year, (day.Month - 1) / 3 * 3 + 1, 1).AddMonths(3);

    public static StateZipTable Build(string rateFile, string boundaryFile, DateOnly today)
    {
        DateOnly[] days = [today, NextQuarter(today)];
        var rates = days.Select(d => ReadRates(rateFile, d)).ToArray();
        var zips = days.Select(_ => new Dictionary<string, ZipTally>()).ToArray();
        var stamps = days.Select(Stamp).ToArray();
        foreach (var line in ReadLines(boundaryFile))
        {
            var fields = line.Replace("\"", "").Split(',');
            if (fields.Length <= CityColumn)
                continue;
            for (var i = 0; i < days.Length; i++)
            {
                if (IsCurrent(fields[1], fields[2], stamps[i]))
                    Add(zips[i], fields, Combined(fields, rates[i]));
            }
        }
        return new StateZipTable(Path.GetFileName(rateFile), Path.GetFileName(boundaryFile),
            [.. days.Select((day, i) => new ZipRates(day, zips[i].ToDictionary(z => z.Key, z => z.Value.Result())))]);
    }

    private static Dictionary<(int Type, string Code), decimal> ReadRates(string file, DateOnly day)
    {
        var stamp = Stamp(day);
        var rates = new Dictionary<(int, string), decimal>();
        foreach (var line in ReadLines(file))
        {
            var f = line.Replace("\"", "").Split(',');
            // state, type, code, rate inside the state, rate for sales from outside the state, food rates, from, to
            if (f.Length >= 9 && IsCurrent(f[7], f[8], stamp) && int.TryParse(f[1], out var type)
                && decimal.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
                rates[(type, type == StateType ? "" : Code(f[2]))] = rate * 100;
        }
        return rates;
    }

    private static decimal Combined(string[] f, Dictionary<(int, string), decimal> rates)
    {
        var total = f[StateColumn].Length > 0 ? Rate(StateType, "") : 0;
        total += Rate(CountyType, f[CountyColumn]) + Rate(CityType, f[CityColumn]);
        // special districts come in threes: source, code, type
        for (var i = FirstSpecial; i + 2 < f.Length; i += 3)
        {
            if (f[i + 1].Length > 0 && int.TryParse(f[i + 2], out var type))
                total += Rate(type, f[i + 1]);
        }
        return total;

        decimal Rate(int type, string code) =>
            code.Length == 0 && type != StateType ? 0 : rates.GetValueOrDefault((type, Code(code)));
    }

    private static void Add(Dictionary<string, ZipTally> zips, string[] f, decimal rate)
    {
        switch (f[0])
        {
            case "Z":
                foreach (var zip in Range(f[ZipLow], f[ZipHigh]))
                    Tally(zip).WholeZip(rate);
                break;
            case "4":
                var count = f[ZipLow] == f[ZipHigh]
                    && int.TryParse(f[ExtensionLow], out var low) && int.TryParse(f[ExtensionHigh], out var high)
                        ? Math.Max(1, high - low + 1)
                        : 1;
                foreach (var zip in Range(f[ZipLow], f[ZipHigh]))
                    Tally(zip).Blocks(rate, count);
                break;
            case "A" when f[AddressZip].Length == 5:
                Tally(f[AddressZip]).Address(rate);
                break;
        }

        ZipTally Tally(string zip)
        {
            if (!zips.TryGetValue(zip, out var tally))
                zips[zip] = tally = new ZipTally();
            return tally;
        }
    }

    private static IEnumerable<string> Range(string low, string high)
    {
        if (!int.TryParse(low, out var first))
            yield break;
        var last = int.TryParse(high, out var parsed) ? Math.Min(parsed, first + 9999) : first;
        for (var zip = first; zip <= last; zip++)
            yield return zip.ToString("00000", CultureInfo.InvariantCulture);
    }

    private static string Stamp(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static bool IsCurrent(string from, string to, string day) =>
        string.CompareOrdinal(from, day) <= 0 && string.CompareOrdinal(day, to) <= 0;

    private static string Code(string code) => code.Trim().TrimStart('0');

    private static IEnumerable<string> ReadLines(string file)
    {
        if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var line in File.ReadLines(file))
                yield return line;
            yield break;
        }
        using var archive = ZipFile.OpenRead(file);
        var entry = archive.Entries.Where(e => e.Length > 0).MaxBy(e => e.Length)
            ?? throw new InvalidDataException($"{Path.GetFileName(file)} is empty.");
        using var reader = new StreamReader(entry.Open());
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    /// <summary>
    /// Collects the rates inside one ZIP code. The usual rate is the one most ZIP+4 blocks have; street
    /// addresses, then the state's whole-ZIP line (which holds the lowest rate) are the fallbacks.
    /// </summary>
    private sealed class ZipTally
    {
        private readonly Dictionary<decimal, long> _blocks = [];
        private readonly Dictionary<decimal, long> _addresses = [];
        private decimal? _wholeZip;

        public void WholeZip(decimal rate) => _wholeZip = rate;
        public void Blocks(decimal rate, int count) => _blocks[rate] = _blocks.GetValueOrDefault(rate) + count;
        public void Address(decimal rate) => _addresses[rate] = _addresses.GetValueOrDefault(rate) + 1;

        public decimal[] Result()
        {
            // Ohio fills all 9,999 blocks of a ZIP with the county rate and has the real rates (with
            // transit tax) only on its street address lines; genuine ZIP+4 numbers never cover every block
            var filler = _blocks.Count == 1 && _blocks.Values.Single() >= 9000 && _addresses.Count > 0;
            var counted = _blocks.Count > 0 && !filler ? _blocks : _addresses;
            var usual = counted.Count > 0 ? counted.MaxBy(c => c.Value).Key : _wholeZip ?? 0;
            var all = _blocks.Keys.Where(_ => !filler).Concat(_addresses.Keys).Append(usual).ToList();
            return [Round(usual), Round(all.Min()), Round(all.Max())];
        }

        private static decimal Round(decimal rate) => decimal.Parse(rate.ToString("0.####", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }
}

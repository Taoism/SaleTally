namespace SaleTally.Core;

public enum TaxSource
{
    /// <summary>No ZIP given, or one that is not in the US states.</summary>
    None,
    /// <summary>The state has one rate everywhere (or no sales tax).</summary>
    StateWide,
    /// <summary>The state's own ZIP code file.</summary>
    OfficialZip,
    /// <summary>Looked up at ZipTax.</summary>
    Online,
    /// <summary>State rate plus the average local rate.</summary>
    StateAverage
}

/// <param name="Percent">Rate used for the calculation.</param>
/// <param name="Low">Lowest rate inside the ZIP code.</param>
/// <param name="High">Highest rate inside the ZIP code.</param>
public sealed record TaxRate(string State, decimal Percent, decimal Low, decimal High, TaxSource Source)
{
    public static TaxRate Unknown { get; } = new("", 0, 0, 0, TaxSource.None);
}

/// <summary>State and average local sales tax, in percent.</summary>
public sealed record StateTax(decimal State, decimal AverageLocal)
{
    public decimal Combined => State + AverageLocal;
}

/// <summary>State averages (Tax Foundation).</summary>
public sealed record StateAverages(string AsOf, decimal UsAverage, IReadOnlyDictionary<string, StateTax> States);

/// <summary>Rates by ZIP code that apply from a date on: the usual, lowest and highest rate in the ZIP.</summary>
public sealed record ZipRates(DateOnly From, IReadOnlyDictionary<string, decimal[]> Zips);

/// <summary>One state's official files, boiled down to ZIP codes.</summary>
public sealed record StateZipTable(string RateFile, string BoundaryFile, IReadOnlyList<ZipRates> Periods)
{
    public decimal[]? Find(string zip, DateOnly day) =>
        Periods.Where(p => p.From <= day).MaxBy(p => p.From)?.Zips.GetValueOrDefault(zip)
        ?? Periods.MinBy(p => p.From)?.Zips.GetValueOrDefault(zip);
}

public sealed class TaxTable(StateAverages averages, IReadOnlyDictionary<string, StateZipTable> states)
{
    public decimal UsAverage => averages.UsAverage;
    public IReadOnlyDictionary<string, StateZipTable> States => states;

    public TaxTable With(string state, StateZipTable table) =>
        new(averages, new Dictionary<string, StateZipTable>(states) { [state] = table });

    public TaxRate Find(string zip, DateOnly day)
    {
        if (StateOf(zip) is not { } state || !averages.States.TryGetValue(state, out var average))
            return TaxRate.Unknown;
        if (states.TryGetValue(state, out var table) && table.Find(zip, day) is { Length: 3 } rate)
            return new TaxRate(state, rate[0], rate[1], rate[2], TaxSource.OfficialZip);
        var source = average.AverageLocal == 0 ? TaxSource.StateWide : TaxSource.StateAverage;
        return new TaxRate(state, average.Combined, average.Combined, average.Combined, source);
    }

    /// <summary>First three digits of the ZIP code: start, end, state.</summary>
    private static readonly (int First, int Last, string State)[] Prefixes =
    [
        (5, 5, "NY"), (10, 27, "MA"), (28, 29, "RI"), (30, 38, "NH"), (39, 49, "ME"), (50, 54, "VT"), (55, 55, "MA"),
        (56, 59, "VT"), (60, 69, "CT"), (70, 89, "NJ"), (100, 149, "NY"), (150, 196, "PA"), (197, 199, "DE"),
        (200, 200, "DC"), (201, 201, "VA"), (202, 205, "DC"), (206, 219, "MD"), (220, 246, "VA"), (247, 268, "WV"),
        (270, 289, "NC"), (290, 299, "SC"), (300, 319, "GA"), (320, 339, "FL"), (341, 349, "FL"), (350, 369, "AL"),
        (370, 385, "TN"), (386, 397, "MS"), (398, 399, "GA"), (400, 427, "KY"), (430, 459, "OH"), (460, 479, "IN"),
        (480, 499, "MI"), (500, 528, "IA"), (530, 549, "WI"), (550, 567, "MN"), (569, 569, "DC"), (570, 577, "SD"),
        (580, 588, "ND"), (590, 599, "MT"), (600, 629, "IL"), (630, 658, "MO"), (660, 679, "KS"), (680, 693, "NE"),
        (700, 714, "LA"), (716, 729, "AR"), (730, 732, "OK"), (733, 733, "TX"), (734, 749, "OK"), (750, 799, "TX"),
        (800, 816, "CO"), (820, 831, "WY"), (832, 838, "ID"), (840, 847, "UT"), (850, 865, "AZ"), (870, 884, "NM"),
        (885, 885, "TX"), (889, 898, "NV"), (900, 961, "CA"), (967, 968, "HI"), (970, 979, "OR"), (980, 994, "WA"),
        (995, 999, "AK")
    ];

    public static string? StateOf(string zip)
    {
        if (zip.Length != 5 || !zip.All(char.IsAsciiDigit))
            return null;
        if (zip == "06390")   // Fishers Island is in New York although it has a Connecticut number
            return "NY";
        var prefix = int.Parse(zip.AsSpan(0, 3), System.Globalization.CultureInfo.InvariantCulture);
        return Prefixes.FirstOrDefault(p => prefix >= p.First && prefix <= p.Last).State;
    }
}

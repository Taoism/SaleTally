using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SaleTally.Core;

/// <summary>
/// Loads fees, categories and tax rates: the copy that ships inside the program, replaced by a newer
/// one from the data folder once something has been updated.
/// </summary>
public sealed class DataStore(string folder)
{
    public const string FeesFile = "fees.json";
    public const string CategoriesFile = "categories.txt";
    public const string TaxFile = "zip-tax.json";
    public const string AveragesFile = "state-averages.json";
    public const string MarketsFile = "markets.json";
    public const string WorldTaxFile = "world-tax.json";
    public const string CaliforniaPlacesFile = "california-places.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() }
    };

    public string Folder { get; } = folder;

    public FeeSchedule LoadFees()
    {
        var shipped = Shipped<FeeSchedule>(FeesFile);
        // a newer program version can bring newer fees than the last update did
        return Saved<FeeSchedule>(FeesFile) is { Rules.Count: > 0 } saved && saved.CheckedAt >= shipped.CheckedAt
            ? saved
            : shipped;
    }

    public void SaveFees(FeeSchedule fees) => Save(FeesFile, JsonSerializer.Serialize(fees, Json));

    public CategoryCatalog LoadCategories()
    {
        var path = Path.Combine(Folder, CategoriesFile);
        try
        {
            if (File.Exists(path) && File.ReadAllLines(path) is { Length: > 1000 } lines)
                return new CategoryCatalog(lines);
        }
        catch (IOException)
        {
            // fall back to the shipped list
        }
        return new CategoryCatalog(ReadShipped(CategoriesFile).Split('\n'));
    }

    public void SaveCategories(IEnumerable<string> paths) => Save(CategoriesFile, string.Join('\n', paths));

    public TaxTable LoadTaxes()
    {
        var states = Shipped<Dictionary<string, StateZipTable>>(TaxFile);
        foreach (var (state, table) in Saved<Dictionary<string, StateZipTable>>(TaxFile) ?? [])
        {
            if (!states.TryGetValue(state, out var shipped) || table.Periods[0].From >= shipped.Periods[0].From)
                states[state] = table;
        }
        return new TaxTable(LoadAverages(), states);
    }

    /// <summary>Every eBay site except ebay.com, whose fees come from <see cref="LoadFees"/>.</summary>
    public static IReadOnlyList<Market> LoadMarkets() => Shipped<List<Market>>(MarketsFile);

    public WorldTax LoadWorldTax()
    {
        var shipped = Shipped<WorldTax>(WorldTaxFile);
        return Saved<WorldTax>(WorldTaxFile) is { Countries.Count: > 0 } saved && saved.CheckedOn >= shipped.CheckedOn ? saved : shipped;
    }

    public void SaveWorldTax(WorldTax taxes) => Save(WorldTaxFile, JsonSerializer.Serialize(taxes, Json));

    public static StateAverages LoadAverages() => Shipped<StateAverages>(AveragesFile);

    /// <summary>By California ZIP code: the cities and counties in it, with the percentage of people living there.</summary>
    public static IReadOnlyDictionary<string, Dictionary<string, decimal>> LoadCaliforniaPlaces() =>
        Shipped<Dictionary<string, Dictionary<string, decimal>>>(CaliforniaPlacesFile);

    public void SaveCaliforniaPlaces(IReadOnlyDictionary<string, Dictionary<string, decimal>> places) =>
        Save(CaliforniaPlacesFile, JsonSerializer.Serialize(places, Json));

    public void SaveTaxes(TaxTable taxes) => Save(TaxFile, JsonSerializer.Serialize(taxes.States, Json));

    private T? Saved<T>(string name) where T : class
    {
        var path = Path.Combine(Folder, name);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null;   // damaged file: the shipped copy still works
        }
    }

    private static T Shipped<T>(string name) =>
        JsonSerializer.Deserialize<T>(ReadShipped(name), Json) ?? throw new InvalidDataException(name);

    private static string ReadShipped(string name)
    {
        using var stream = typeof(DataStore).Assembly.GetManifestResourceStream("SaleTally.Core.Data." + name)
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Save(string name, string text)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        // write next to it first, so a crash never leaves half a file
        File.WriteAllText(path + ".new", text);
        File.Move(path + ".new", path, overwrite: true);
    }
}

using System.Globalization;
using SaleTally.Core;

// Builds the data that ships inside SaleTally:
//   DataTool fees <saved selling fees page.html> <data folder>
//   DataTool categories <CategoryIDs-US.csv> <data folder>
//   DataTool taxes <folder with state files> <data folder>
//   DataTool california <folder with Census and rate files, see README> <data folder>
if (args is not [var command, var input, var output])
{
    await Console.Error.WriteLineAsync("usage: DataTool fees|categories|taxes|california <input> <data folder>");
    return 1;
}
var store = new DataStore(output);
switch (command)
{
    case "fees":
        var fees = FeePageParser.Parse(await File.ReadAllTextAsync(input), File.GetLastWriteTime(input));
        store.SaveFees(fees);
        foreach (var rule in fees.Rules)
            Console.WriteLine($"{rule.Name}\n    {rule.Describe()}");
        break;
    case "categories":
        var paths = ReadCategories(input);
        store.SaveCategories(paths);
        Console.WriteLine($"{paths.Count} categories");
        break;
    case "taxes":
        BuildTaxes(input);
        break;
    case "california":
        BuildCalifornia(input);
        break;
    default:
        return 1;
}
return 0;

static List<string> ReadCategories(string csv)
{
    // eBay's downloadable list still has some names from before eBay renamed them
    (string Old, string New)[] renamed =
    [
        ("Books > ", "Books & Magazines > "),
        ("DVDs & Movies > ", "Movies & TV > "),
        ("Music > Records", "Music > Vinyl Records"),
        ("Collectibles > Comics > ", "Collectibles > Comic Books & Memorabilia > "),
        ("Clothing, Shoes & Accessories > Women's", "Clothing, Shoes & Accessories > Women > Women's"),
        ("Clothing, Shoes & Accessories > Men's", "Clothing, Shoes & Accessories > Men > Men's")
    ];
    var paths = File.ReadLines(csv).Skip(1)
        .Select(l => l[(l.IndexOf(',', StringComparison.Ordinal) + 1)..].Trim().Trim('"').Replace("\"\"", "\""))
        .Where(p => p.Length > 0)
        .Select(p => renamed.FirstOrDefault(r => p.StartsWith(r.Old, StringComparison.Ordinal)) is { Old: not null } r ? r.New + p[r.Old.Length..] : p)
        .ToList();
    // the list leaves out eBay Motors
    string[] motors =
    [
        "Parts & Accessories > Car & Truck Parts & Accessories", "Parts & Accessories > Motorcycle & Scooter Parts & Accessories",
        "Parts & Accessories > ATV, Side-by-Side & UTV Parts & Accessories", "Parts & Accessories > Boat Parts",
        "Parts & Accessories > Other Vehicle Parts & Accessories", "Automotive Tools & Supplies", "Safety & Security Accessories",
        "Cars & Trucks", "Motorcycles", "Boats", "Powersports", "Trailers", "Other Vehicles"
    ];
    paths.AddRange(motors.Select(p => "eBay Motors > " + p));
    return [.. paths.Distinct(StringComparer.OrdinalIgnoreCase)];
}

void BuildTaxes(string folder)
{
    var today = DateOnly.FromDateTime(DateTime.Today);
    var averages = DataStore.LoadAverages();
    var files = Directory.GetFiles(folder).ToLookup(f => Path.GetFileName(f)[..3].ToUpperInvariant());
    var tables = averages.States.Keys.AsParallel().WithDegreeOfParallelism(4)
        .Where(s => files[s + "R"].Any() && files[s + "B"].Any())
        .Select(s => (State: s, Table: StateTaxFiles.Build(files[s + "R"].Single(), files[s + "B"].Single(), today)))
        .ToDictionary(t => t.State, t => t.Table);
    // California comes from its own command
    if (store.LoadTaxes().States.TryGetValue(CaliforniaTax.State, out var california))
        tables[CaliforniaTax.State] = california;
    store.SaveTaxes(new TaxTable(averages, tables));
    foreach (var (state, table) in tables.OrderBy(t => t.Key))
    {
        var zips = table.Periods[0].Zips;
        var mean = zips.Count == 0 ? 0 : zips.Values.Average(r => r[0]);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{state} zips {zips.Count,5}  mean {mean,6:0.00}  published average {averages.States[state].Combined,6:0.00}  low {zips.Values.Min(r => r[1]),5:0.##}  high {zips.Values.Max(r => r[2]),5:0.##}"));
    }
}

// place.txt, county.txt: Census 2020 ZIP-to-place and ZIP-to-county relationship files
// blocks.txt: ZIP|block, people.txt: block|place|people, both cut from Census 2020 files
void BuildCalifornia(string folder)
{
    // names where the Census and the state's rate file differ
    var renamed = new Dictionary<string, string>
    {
        ["Angels"] = "Angels Camp", ["Commerce"] = "City of Commerce", ["Industry"] = "City of Industry",
        ["El Paso de Robles (Paso Robles)"] = "Paso Robles", ["San Buenaventura (Ventura)"] = "Ventura"
    };
    var placeNames = Relationship("place.txt")
        .Where(f => f[9].StartsWith("06", StringComparison.Ordinal))
        .DistinctBy(f => f[9])
        // towns that are not cities pay the county's rate; Mountain House became a city after the Census
        .Where(f => f[14].StartsWith('C') || f[10] == "Mountain House CDP")
        .Select(f => (Code: f[9][2..], Name: f[10][..f[10].LastIndexOf(' ')]))
        .ToDictionary(p => p.Code, p => renamed.GetValueOrDefault(p.Name, p.Name));
    var counties = Relationship("county.txt").Where(f => f[9].StartsWith("06", StringComparison.Ordinal))
        .DistinctBy(f => f[9]).ToDictionary(f => f[9], f => f[10]);
    var blocks = File.ReadLines(Path.Combine(folder, "people.txt")).Select(l => l.Split('|'))
        .ToDictionary(f => f[0], f => (Place: placeNames.GetValueOrDefault(f[1]) ?? counties[f[0][..5]], People: int.Parse(f[2], CultureInfo.InvariantCulture)));
    var places = File.ReadLines(Path.Combine(folder, "blocks.txt")).Select(l => l.Split('|'))
        .GroupBy(f => f[0], f => blocks[f[1]])
        .ToDictionary(z => z.Key, z =>
        {
            // where nobody lives, every block counts the same
            var nobody = z.All(b => b.People == 0);
            var total = nobody ? z.Count() : z.Sum(b => b.People);
            return z.GroupBy(b => b.Place)
                .Select(p => (p.Key, Share: Math.Round(100m * (nobody ? p.Count() : p.Sum(b => b.People)) / total, 1)))
                .Where(p => p.Share > 0).OrderByDescending(p => p.Share).ToDictionary(p => p.Key, p => p.Share);
        });
    store.SaveCaliforniaPlaces(places);

    var files = CaliforniaTax.ReadPage(string.Concat(Directory.GetFiles(folder, "SalesTaxRates*.xlsx").Select(f => $"href=\"/{Path.GetFileName(f)}\"")));
    var periods = files.Select(f =>
    {
        using var xlsx = File.OpenRead(Path.Combine(folder, f.Name));
        return (f.From, CaliforniaTax.ReadRates(xlsx));
    }).ToList();
    var table = CaliforniaTax.Build(CaliforniaTax.FileKey(files.Select(f => f.Name)), periods, places);
    store.SaveTaxes(store.LoadTaxes().With(CaliforniaTax.State, table));
    var rates = table.Periods[0].Zips.Values;
    Console.WriteLine($"{places.Count} ZIP codes, {rates.Count(r => r[1] != r[2])} with several rates, mean {rates.Average(r => r[0]):0.00}, {table.RateFile}");

    IEnumerable<string[]> Relationship(string name) =>
        File.ReadLines(Path.Combine(folder, name)).Skip(1).Select(l => l.Split('|')).Where(f => f[1].Length > 0);
}

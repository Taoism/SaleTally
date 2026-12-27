using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SaleTally.Core;

/// <summary>Downloads the category list with eBay's official Taxonomy API (needs a free developer key).</summary>
public sealed class EbayCategoryClient(HttpClient http, string clientId, string clientSecret)
{
    private const string Api = "https://api.ebay.com/commerce/taxonomy/v1/";
    private const string Motors = "eBay Motors";

    /// <summary>Returns the new list, or null when eBay's version is still <paramref name="knownVersion"/>.</summary>
    public async Task<(string Version, IReadOnlyList<string> Paths)?> GetIfChangedAsync(string? knownVersion, CancellationToken cancel)
    {
        var token = await GetTokenAsync(cancel);
        var main = await GetTreeInfoAsync("EBAY_US", token, cancel);
        var motors = await GetTreeInfoAsync("EBAY_MOTORS_US", token, cancel);
        var version = $"{main.Id}:{main.Version}/{motors.Id}:{motors.Version}";
        if (version == knownVersion)
            return null;

        var paths = new List<string>();
        using (var tree = await GetAsync("category_tree/" + main.Id, token, cancel))
            ReadTree(tree.RootElement, paths);
        if (motors.Id != main.Id)
        {
            var motorPaths = new List<string>();
            using (var tree = await GetAsync("category_tree/" + motors.Id, token, cancel))
                ReadTree(tree.RootElement, motorPaths);
            paths.AddRange(motorPaths.Select(p => p.StartsWith(Motors, StringComparison.OrdinalIgnoreCase) ? p : $"{Motors} > {p}"));
        }
        if (paths.Count < 5000)
            throw new InvalidDataException("eBay sent an incomplete category list.");
        return (version, [.. paths.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private async Task<string> GetTokenAsync(CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.ebay.com/identity/v1/oauth2/token");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}")));
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["scope"] = "https://api.ebay.com/oauth/api_scope"
        });
        using var response = await http.SendAsync(request, cancel);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            throw new InvalidOperationException("eBay did not accept the App ID and Cert ID.");
        response.EnsureSuccessStatusCode();
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancel);
        return json!.RootElement.GetProperty("access_token").GetString()!;
    }

    private async Task<(string Id, string Version)> GetTreeInfoAsync(string marketplace, string token, CancellationToken cancel)
    {
        using var json = await GetAsync("get_default_category_tree_id?marketplace_id=" + marketplace, token, cancel);
        return (json.RootElement.GetProperty("categoryTreeId").GetString()!,
            json.RootElement.GetProperty("categoryTreeVersion").GetString()!);
    }

    private async Task<JsonDocument> GetAsync(string path, string token, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        return await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 128 }, cancel);
    }

    /// <summary>Collects the path of every category that has no children: the ones an item can be listed in.</summary>
    public static void ReadTree(JsonElement tree, List<string> paths)
    {
        foreach (var child in Children(tree.GetProperty("rootCategoryNode")))
            Walk(child, "");

        void Walk(JsonElement node, string parent)
        {
            var name = node.GetProperty("category").GetProperty("categoryName").GetString();
            var path = parent.Length == 0 ? name! : $"{parent} > {name}";
            var leaf = true;
            foreach (var child in Children(node))
            {
                leaf = false;
                Walk(child, path);
            }
            if (leaf)
                paths.Add(path);
        }

        static IEnumerable<JsonElement> Children(JsonElement node) =>
            node.TryGetProperty("childCategoryTreeNodes", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray()
                : [];
    }
}

/// <summary>Looks up one ZIP code at ZipTax (free account: 100 lookups a month).</summary>
public sealed class ZipTaxClient(HttpClient http, string apiKey)
{
    public async Task<TaxRate?> FindAsync(string zip, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.zip-tax.com/request/v60?postalcode=" + Uri.EscapeDataString(zip));
        request.Headers.Add("X-API-KEY", apiKey);
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
            return null;
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancel);
        return Read(json!.RootElement);
    }

    public static TaxRate? Read(JsonElement json)
    {
        if (!json.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
            return null;
        var rates = results.EnumerateArray().Select(r => r.GetProperty("taxSales").GetDecimal() * 100).Order().ToList();
        // several rates and no address to choose by: take the middle one
        return new TaxRate(results[0].GetProperty("geoState").GetString() ?? "",
            rates[rates.Count / 2], rates[0], rates[^1], TaxSource.Online);
    }
}

/// <summary>Keeps the official ZIP files current: only states that posted a new file are downloaded.</summary>
public sealed class StateTaxUpdater(HttpClient http)
{
    public async Task<TaxTable> UpdateAsync(TaxTable taxes, DateOnly today, Action<TaxTable> stateDone, CancellationToken cancel)
    {
        taxes = await UpdateCaliforniaAsync(taxes, stateDone, cancel);
        var rates = StateTaxFiles.ReadListing(await http.GetStringAsync(StateTaxFiles.RatesUrl, cancel));
        var boundaries = StateTaxFiles.ReadListing(await http.GetStringAsync(StateTaxFiles.BoundariesUrl, cancel));
        foreach (var (state, rateFile) in rates.OrderBy(r => r.Key))
        {
            if (!boundaries.TryGetValue(state, out var boundaryFile))
                continue;
            taxes.States.TryGetValue(state, out var known);
            if (known?.RateFile == rateFile && known.BoundaryFile == boundaryFile)
                continue;
            if (await BuildAsync(rateFile, boundaryFile, today, cancel) is { } table && IsBelievable(table, known))
            {
                taxes = taxes.With(state, table);
                stateDone(taxes);
            }
        }
        return taxes;
    }

    private async Task<TaxTable> UpdateCaliforniaAsync(TaxTable taxes, Action<TaxTable> stateDone, CancellationToken cancel)
    {
        try
        {
            var files = CaliforniaTax.ReadPage(await http.GetStringAsync(CaliforniaTax.PageUrl, cancel));
            var key = CaliforniaTax.FileKey(files.Select(f => f.Name));
            taxes.States.TryGetValue(CaliforniaTax.State, out var known);
            if (files.Count == 0 || known?.RateFile == key)
                return taxes;
            var periods = new List<(DateOnly, Dictionary<string, decimal>)>();
            foreach (var file in files)
            {
                using var xlsx = new MemoryStream(await http.GetByteArrayAsync(file.Url, cancel));
                periods.Add((file.From, CaliforniaTax.ReadRates(xlsx)));
            }
            var table = CaliforniaTax.Build(key, periods, DataStore.LoadCaliforniaPlaces());
            if (!IsBelievable(table, known))
                return taxes;
            taxes = taxes.With(CaliforniaTax.State, table);
            stateDone(taxes);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or FormatException or System.Xml.XmlException)
        {
            // California keeps its old rates; the next check tries again
        }
        return taxes;
    }

    private async Task<StateZipTable?> BuildAsync(string rateFile, string boundaryFile, DateOnly today, CancellationToken cancel)
    {
        var folder = Directory.CreateTempSubdirectory("saletally-");
        try
        {
            var rates = await DownloadAsync(StateTaxFiles.RatesUrl, rateFile, folder.FullName, cancel);
            var boundaries = await DownloadAsync(StateTaxFiles.BoundariesUrl, boundaryFile, folder.FullName, cancel);
            return await Task.Run(() => StateTaxFiles.Build(rates, boundaries, today), cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException)
        {
            return null;   // this state keeps its old rates; the next check tries again
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private async Task<string> DownloadAsync(string baseUrl, string name, string folder, CancellationToken cancel)
    {
        var path = Path.Combine(folder, name);
        using var response = await http.GetAsync(baseUrl + name, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        await using var file = File.Create(path);
        await response.Content.CopyToAsync(file, cancel);
        return path;
    }

    /// <summary>A new file that suddenly lost half its ZIP codes, or has absurd rates, is not used.</summary>
    public static bool IsBelievable(StateZipTable table, StateZipTable? known)
    {
        var zips = table.Periods[0].Zips;
        return zips.Count > 0
            && zips.Values.All(r => r[2] is >= 0 and < 20)
            && (known is null || zips.Count * 2 >= known.Periods[0].Zips.Count);
    }
}

/// <summary>European VAT rates from the community-kept list at github.com/ibericode/vat-rates.</summary>
public static class VatRates
{
    public const string Url = "https://raw.githubusercontent.com/ibericode/vat-rates/master/vat-rates.json";

    /// <summary>The usual rate per country on a day.</summary>
    public static Dictionary<string, decimal> Read(JsonElement json, DateOnly day)
    {
        var rates = new Dictionary<string, decimal>();
        var stamp = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var country in json.GetProperty("items").EnumerateObject())
        {
            var current = country.Value.EnumerateArray()
                .Where(p => string.CompareOrdinal(p.GetProperty("effective_from").GetString(), stamp) <= 0)
                .MaxBy(p => p.GetProperty("effective_from").GetString(), StringComparer.Ordinal);
            if (current.ValueKind == JsonValueKind.Object)
                rates[country.Name] = current.GetProperty("rates").GetProperty("standard").GetDecimal();
        }
        return rates;
    }
}

using System.Text.Json;
using SaleTally.Core;

namespace SaleTally;

/// <summary>
/// Background updates. Nothing here may disturb the person using the calculator: when a check fails,
/// the data already on the computer stays in use and the next check tries again.
/// </summary>
public sealed class Updater(DataStore store, AppSettings settings)
{
    private readonly HttpClient _http = CreateClient();
    private bool _running;

    public string TaxStatus { get; private set; } = "";
    public string CategoryStatus { get; private set; } = "";

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        // the state tax files are big and their server is slow
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SaleTally/1.0");
        return client;
    }

    public async Task RunAsync(TaxTable taxes, WorldTax world, Action<TaxTable> taxesUpdated, Action<WorldTax> worldUpdated,
        Action<CategoryCatalog> categoriesUpdated, CancellationToken cancel)
    {
        if (_running)
            return;
        _running = true;
        try
        {
            if (settings.CategoriesChecked < DateTimeOffset.Now.AddDays(-1))
                await Quietly(() => UpdateCategoriesAsync(categoriesUpdated, cancel), s => CategoryStatus = s);
            if (settings.VatChecked < DateTimeOffset.Now.AddDays(-1))
                await Quietly(() => UpdateVatAsync(world, worldUpdated, cancel), s => TaxStatus = s);
            if (settings.TaxesChecked < DateTimeOffset.Now.AddDays(-1))
                await Quietly(() => UpdateTaxesAsync(taxes, taxesUpdated, cancel), s => TaxStatus = s);
        }
        finally
        {
            _running = false;
        }
    }

    private async Task UpdateCategoriesAsync(Action<CategoryCatalog> updated, CancellationToken cancel)
    {
        if (AppSettings.Unprotect(settings.EbayCertIdProtected) is not { } secret || settings.EbayAppId is not { Length: > 0 } id)
            return;
        var client = new EbayCategoryClient(_http, id, secret);
        if (await client.GetIfChangedAsync(settings.CategoryVersion, cancel) is var (version, paths))
        {
            store.SaveCategories(paths);
            settings.CategoryVersion = version;
            updated(new CategoryCatalog(paths));
        }
        settings.CategoriesChecked = DateTimeOffset.Now;
        settings.Save();
        CategoryStatus = Loc.T("Up to date.");
    }

    private async Task UpdateVatAsync(WorldTax world, Action<WorldTax> updated, CancellationToken cancel)
    {
        using var json = JsonDocument.Parse(await _http.GetStringAsync(VatRates.Url, cancel));
        var today = DateOnly.FromDateTime(DateTime.Today);
        var table = world.With(VatRates.Read(json.RootElement, today), today);
        store.SaveWorldTax(table);
        updated(table);
        settings.VatChecked = DateTimeOffset.Now;
        settings.Save();
    }

    private async Task UpdateTaxesAsync(TaxTable taxes, Action<TaxTable> updated, CancellationToken cancel)
    {
        await new StateTaxUpdater(_http).UpdateAsync(taxes, DateOnly.FromDateTime(DateTime.Today), table =>
        {
            store.SaveTaxes(table);
            updated(table);
        }, cancel);
        settings.TaxesChecked = DateTimeOffset.Now;
        settings.Save();
        TaxStatus = Loc.T("Up to date.");
    }

    private static async Task Quietly(Func<Task> work, Action<string> report)
    {
        try
        {
            await Task.Run(work);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or JsonException
                                      or InvalidDataException or InvalidOperationException or KeyNotFoundException)
        {
            report(Loc.T("Last check failed:") + " " + e.Message);
        }
    }

    /// <summary>Tries the eBay keys. Returns null when they work, otherwise what went wrong.</summary>
    public async Task<string?> TestEbayAsync(string id, string secret)
    {
        try
        {
            await new EbayCategoryClient(_http, id.Trim(), secret.Trim()).GetIfChangedAsync(null, CancellationToken.None);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or InvalidDataException or JsonException or KeyNotFoundException)
        {
            return e.Message;
        }
    }

    public Task<TaxRate?> LookUpZipAsync(string zip, CancellationToken cancel) =>
        AppSettings.Unprotect(settings.ZipTaxKeyProtected) is { } key ? LookUpZipAsync(zip, key, cancel) : Task.FromResult<TaxRate?>(null);

    public async Task<TaxRate?> LookUpZipAsync(string zip, string key, CancellationToken cancel)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            return await new ZipTaxClient(_http, key.Trim()).FindAsync(zip, limit.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException
                                      or InvalidOperationException or FormatException)
        {
            return null;   // the state average is good enough
        }
    }
}

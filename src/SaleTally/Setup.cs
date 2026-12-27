using System.Globalization;
using SaleTally.Core;
using static SaleTally.Loc;

namespace SaleTally;

/// <summary>What the main and settings windows both need to know about countries, eBay sites and taxes.</summary>
internal static class Setup
{
    public static IReadOnlyList<Market> Markets { get; } = DataStore.LoadMarkets();

    public static string CountryOf(AppSettings settings, WorldTax world)
    {
        var country = settings.Country ?? RegionInfo.CurrentRegion.TwoLetterISORegionName;
        return world.Countries.ContainsKey(country) ? country : "US";
    }

    public static string UsualSite(string country) => Countries.SiteOf(country, Markets.Select(m => m.Country));

    /// <summary>Null means ebay.com.</summary>
    public static Market? MarketOf(AppSettings settings, string country)
    {
        var site = settings.Site ?? UsualSite(country);
        return Markets.FirstOrDefault(m => m.Country == site);
    }

    public static IReadOnlyList<Choice> CountryChoices(WorldTax world) =>
        [.. world.Countries.Keys.Select(c => new Choice(c, CountryName(c))).OrderBy(c => c.Text, StringComparer.Create(Culture, true))];

    public static IReadOnlyList<Choice> RegionChoices(CountryTax country) =>
    [
        new Choice(null, T("Not sure, or anywhere else ({0})", Percent(country.Rate))),
        .. (country.Regions ?? []).Select(r => new Choice(r.Code, $"{r.Name} ({Percent(r.Rate)})"))
    ];

    public static string TaxName(string country, CountryTax tax) => tax.Kind switch
    {
        "ICMS" => "ICMS",
        "GST" => country == "CA" ? "GST/HST/PST" : "GST",
        "SalesTax" => T("Sales tax"),
        _ => T("VAT")
    };

    /// <summary>The rates of a fee rule in the program's language.</summary>
    public static string Describe(FeeRule rule)
    {
        var parts = rule.Portions.Where(p => p.Percent > 0 || p.Over == 0).Select(p =>
                p.UpTo is null && p.Over == 0 ? Percent(p.Percent)
                : p.UpTo is null ? T("{0} over {1}", Percent(p.Percent), WholeMoney(p.Over))
                : p.Over == 0 ? T("{0} up to {1}", Percent(p.Percent), WholeMoney(p.UpTo.Value))
                : T("{0} from {1} to {2}", Percent(p.Percent), WholeMoney(p.Over), WholeMoney(p.UpTo.Value)))
            .Concat(rule.Brackets.Select(b => T("{0} of the whole sale", b.Min is { } min
                ? T("{0} over {1}", Percent(b.Percent), WholeMoney(min))
                : T("{0} up to {1}", Percent(b.Percent), WholeMoney(b.Max ?? 0)))));
        return string.Join("; ", parts);
    }
}

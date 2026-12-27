namespace SaleTally.Core;

/// <summary>Extra percentage for buyers abroad. <paramref name="To"/> holds country codes, EURO, EUROPE or *.</summary>
public sealed record InternationalFee(IReadOnlyList<string> To, decimal Percent);

/// <summary>A fee eBay adds for the buyer when a private person sells; the seller does not pay it.</summary>
public sealed record BuyerFee(decimal Fixed, IReadOnlyList<FeePortion> Portions)
{
    public decimal On(decimal price) => price <= 0 ? 0 : Fixed + Portions.Sum(p => Calculator.PortionOf(price, p) * p.Percent / 100);
}

/// <summary>How sure the shipped fees of an eBay site are.</summary>
public enum FeeCertainty
{
    /// <summary>Read from eBay's own page.</summary>
    Official,
    /// <summary>Several independent guides agree.</summary>
    Good,
    /// <summary>Only one or two guides, or they differ in details.</summary>
    Unsure
}

/// <summary>One eBay site with its fees.</summary>
public sealed record Market(
    string Country,
    string Site,
    string Currency,
    string Culture,
    string HelpPage,
    FeeCertainty Certainty,
    DateOnly CheckedOn,
    FeeSchedule Private,
    FeeSchedule? Business,
    IReadOnlyDictionary<string, string> Keywords)
{
    /// <summary>What the two kinds of sellers are called; null for the usual private and business.</summary>
    public string? PrivateLabel { get; init; }
    public string? BusinessLabel { get; init; }

    public CategoryCatalog Catalog(FeeSchedule fees) => new(fees.Rules.SelectMany(r => r.Categories), Keywords);

    public FeeSchedule FeesFor(bool business) => business && Business is not null ? Business : Private;

    /// <summary>eBay's page for this kind of seller: 4822 is the private one and 4809 the business one on every site.</summary>
    public Uri HelpPageFor(bool business) =>
        new(Business is null ? HelpPage : HelpPage[..HelpPage.LastIndexOf('=')] + (business ? "=4809" : "=4822"));

    public static decimal InternationalPercent(FeeSchedule fees, string site, string buyer)
    {
        if (buyer == site)
            return 0;
        return fees.International.Count == 0
            ? fees.InternationalPercent
            : fees.International.FirstOrDefault(f => f.To.Any(t => Countries.IsIn(buyer, t)))?.Percent ?? 0;
    }
}

public static class Countries
{
    private static readonly HashSet<string> Euro =
        [.. "AD AT BE BG CY DE EE ES FI FR GR HR IE IT LT LU LV MC ME MT NL PT SI SK SM VA XK".Split(' ')];
    private static readonly HashSet<string> Europe =
        [.. Euro, .. "AL AM AZ BA BY CH CZ DK FO GB GE GG GI GL HU IM IS JE LI MD MK NO PL RO RS RU SE TR UA".Split(' ')];
    private static readonly HashSet<string> EuropeanUnion =
        [.. "AT BE BG CY CZ DE DK EE ES FI FR GR HR HU IE IT LT LU LV MC MT NL PL PT RO SE SI SK".Split(' ')];
    /// <summary>Places where eBay collects the tax on imports from the buyer. Elsewhere customs does.</summary>
    private static readonly HashSet<string> EbayCollects =
        [.. EuropeanUnion, .. "US GB IM AU NZ CA NO JE KZ".Split(' ')];
    /// <summary>Prices are shown without tax here; it is added at checkout.</summary>
    private static readonly HashSet<string> TaxOnTop = ["US", "CA", "PR"];

    /// <summary>The eBay site people in a country normally sell on; ebay.com where eBay has no site of its own.</summary>
    private static readonly Dictionary<string, string> Neighbours = new()
    {
        ["IM"] = "GB", ["JE"] = "GB", ["GG"] = "GB", ["GI"] = "GB", ["MC"] = "FR", ["AD"] = "ES", ["SM"] = "IT", ["VA"] = "IT", ["LI"] = "CH"
    };

    public static bool IsIn(string country, string group) => group switch
    {
        "*" => true,
        "EURO" => Euro.Contains(country),
        "EUROPE" => Europe.Contains(country),
        _ => country == group
    };

    public static string SiteOf(string country, IEnumerable<string> sites)
    {
        var site = Neighbours.GetValueOrDefault(country, country);
        return sites.Contains(site) ? site : "US";
    }

    public static TaxMode ModeFor(string seller, string buyer)
    {
        if (seller == buyer)
            return TaxOnTop.Contains(seller) ? TaxMode.Added : TaxMode.Included;
        if (EuropeanUnion.Contains(seller) && EuropeanUnion.Contains(buyer))
            return TaxMode.Included;
        return EbayCollects.Contains(buyer) ? TaxMode.Added : TaxMode.AtCustoms;
    }
}

public enum TaxMode
{
    /// <summary>eBay adds the tax to what the buyer pays, and counts it for its fee.</summary>
    Added,
    /// <summary>The price already contains the tax.</summary>
    Included,
    /// <summary>The buyer pays it to customs or the carrier; eBay never sees it.</summary>
    AtCustoms
}

/// <summary>A state, province or region with its own rate.</summary>
public sealed record TaxRegion(string Code, string Name, decimal Rate);

/// <param name="Rate">Usual rate in percent; 0 when the country has no such tax.</param>
/// <param name="Kind">VAT, GST, ICMS or SalesTax: decides what the tax is called.</param>
public sealed record CountryTax(decimal Rate, string Kind, IReadOnlyList<TaxRegion>? Regions = null)
{
    /// <summary>Brazil counts its tax as part of the price it is charged on: 18% of the price, not 18% on top.</summary>
    public bool PartOfPrice => Kind == "ICMS";

    public decimal RateIn(string? region) => Regions?.FirstOrDefault(r => r.Code == region)?.Rate ?? Rate;
}

/// <summary>VAT, GST and similar taxes of the world. US sales tax lives in <see cref="TaxTable"/>.</summary>
public sealed record WorldTax(DateOnly CheckedOn, IReadOnlyDictionary<string, CountryTax> Countries)
{
    /// <summary>Replaces usual rates, keeping regions; absurd rates and unknown countries are ignored.</summary>
    public WorldTax With(IReadOnlyDictionary<string, decimal> rates, DateOnly day)
    {
        var updated = new Dictionary<string, CountryTax>(Countries);
        foreach (var (code, rate) in rates)
        {
            if (rate is >= 3 and <= 35 && updated.TryGetValue(code, out var known))
                updated[code] = known with { Rate = rate };
        }
        return new WorldTax(day, updated);
    }
}

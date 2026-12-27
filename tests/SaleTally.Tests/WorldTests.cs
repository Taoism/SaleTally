using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SaleTally.Core;

namespace SaleTally.Tests;

public partial class WorldTests
{
    private static readonly IReadOnlyList<Market> Markets = DataStore.LoadMarkets();
    private static readonly WorldTax World = new DataStore(Path.Combine(Path.GetTempPath(), "saletally-none")).LoadWorldTax();

    private static SaleResult Sell(string site, bool business, string? category, SaleInput sale)
    {
        var fees = Markets.Single(m => m.Country == site).FeesFor(business);
        return Calculator.Calculate(sale with { TaxMode = TaxMode.Included }, CategoryCatalog.RuleFor(fees, category), fees);
    }

    public static TheoryData<string, bool> Schedules()
    {
        var data = new TheoryData<string, bool>();
        foreach (var market in Markets)
        {
            data.Add(market.Country, false);
            if (market.Business is not null)
                data.Add(market.Country, true);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Schedules))]
    public void Fee_tables_are_complete(string site, bool business)
    {
        var market = Markets.Single(m => m.Country == site);
        var fees = market.FeesFor(business);
        Assert.Single(fees.Rules, r => r.IsDefault);
        var names = fees.Rules.SelectMany(r => r.Categories).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(fees.Rules, rule =>
        {
            Assert.True(rule.Portions.Count > 0 != rule.Brackets.Count > 0);
            Assert.All(rule.Categories, c => Assert.Same(rule, CategoryCatalog.RuleFor(fees, c)));
            if (rule.Portions.Count == 0)
                return;
            // the steps join up, from zero to infinity
            Assert.Equal(0, rule.Portions[0].Over);
            Assert.Null(rule.Portions[^1].UpTo);
            for (var i = 1; i < rule.Portions.Count; i++)
                Assert.Equal(rule.Portions[i - 1].UpTo, rule.Portions[i].Over);
        });
        Assert.True(World.Countries.ContainsKey(site));
        Assert.All(market.Keywords.Keys, k => Assert.Contains(k, names));
        Assert.Contains("ebay.", new Uri(market.HelpPage).Host);
    }

    [Theory]   // worked examples of the published guides
    [InlineData("GB", 50, 2.70)]
    [InlineData("GB", 100, 4.70)]
    [InlineData("GB", 9000, 86.70)]
    [InlineData("FR", 80, 3.90)]
    [InlineData("AU", 50, 3.70)]
    [InlineData("AU", 500, 30.70)]
    [InlineData("DE", 50, 0)]
    public void Buyer_protection_fee(string site, decimal price, decimal fee)
    {
        var r = Sell(site, false, null, new SaleInput { Price = price });
        Assert.Equal((fee, 0m, price), (r.BuyerFee, r.TotalFees, r.YouKeep));
    }

    [Theory]
    [InlineData("AU", null, 5000, 561.30)]
    [InlineData("GB", null, 10, 1.96)]                                // 1.29 + 0.30 + 0.04, plus 20% VAT, listing fee aside
    [InlineData("GB", "Jewellery & Watches", 1500, 209.58)]           // 149 + 20 + 0.40 + 5.25, plus 20% VAT
    [InlineData("GB", "Clothes, Shoes & Accessories > Men's Trainers", 100, 9.30)]
    public void Business_fees(string site, string? category, decimal price, decimal expected)
    {
        var r = Sell(site, true, category, new SaleInput { Price = price });
        var vat = site == "GB" ? 1.2m : 1m;
        var withoutListing = Math.Round((r.TotalFees - r.VatOnFees - r.InsertionFee) * vat, 2);
        Assert.InRange(withoutListing, expected - 0.01m, expected + 0.01m);
    }

    [Fact]
    public void Registered_seller_hands_in_the_VAT_and_pays_none_on_the_fees()
    {
        var sale = new SaleInput { Price = 120, TaxPercent = 20 };
        var plain = Sell("GB", true, "Toys & Games", sale);
        var registered = Sell("GB", true, "Toys & Games", sale with { VatRegistered = true });
        // 13.08 selling fee + 0.40 + 0.42 regulatory + 0.30 listing
        Assert.Equal(14.20m, registered.TotalFees);
        Assert.Equal(17.04m, plain.TotalFees);
        Assert.Equal((0m, 102.96m), (plain.TaxOwed, plain.YouKeep));
        Assert.Equal((20m, 85.80m), (registered.TaxOwed, registered.YouKeep));
    }

    [Fact]
    public void Brazil_counts_its_tax_inside_the_price()
    {
        var fees = Markets.Single(m => m.Country == "CA").Private;
        var r = Calculator.Calculate(new SaleInput { Price = 100, TaxPercent = 18, TaxMode = TaxMode.Included, TaxIsPartOfPrice = true, VatRegistered = true },
            CategoryCatalog.RuleFor(fees, null), fees);
        Assert.Equal(18m, r.TaxOwed);
    }

    [Fact]
    public void Own_percentage_replaces_the_category_one()
    {
        var r = Sell("DE", true, "Münzen", new SaleInput { Price = 100, OwnFeePercent = 8 });
        Assert.Equal(8m, r.FinalValueFee);
    }

    [Theory]
    [InlineData("US", "US", TaxMode.Added)]
    [InlineData("CA", "CA", TaxMode.Added)]
    [InlineData("GB", "GB", TaxMode.Included)]
    [InlineData("DE", "FR", TaxMode.Included)]
    [InlineData("GB", "DE", TaxMode.Added)]
    [InlineData("GB", "US", TaxMode.Added)]
    [InlineData("US", "BR", TaxMode.AtCustoms)]
    [InlineData("US", "CH", TaxMode.AtCustoms)]
    public void Who_collects_the_tax(string seller, string buyer, TaxMode mode) => Assert.Equal(mode, Countries.ModeFor(seller, buyer));

    [Theory]
    [InlineData("GB", true, "GB", 0)]
    [InlineData("GB", true, "NO", 1.05)]
    [InlineData("GB", true, "US", 1.8)]
    [InlineData("GB", true, "JP", 2)]
    [InlineData("GB", false, "FR", 3)]
    [InlineData("DE", true, "FR", 0)]
    [InlineData("DE", true, "GB", 1.2)]
    [InlineData("DE", true, "PL", 1.6)]
    [InlineData("DE", true, "BR", 3.3)]
    [InlineData("CA", false, "US", 0.4)]
    public void International_fee_depends_on_the_buyer(string site, bool business, string buyer, decimal percent) =>
        Assert.Equal(percent, Market.InternationalPercent(Markets.Single(m => m.Country == site).FeesFor(business), site, buyer));

    [Theory]
    [InlineData("BR", "US", "pt-BR")]
    [InlineData("GB", "GB", "en-GB")]
    [InlineData("AT", "AT", "de")]
    [InlineData("MX", "US", "es")]
    [InlineData("JE", "GB", "en-GB")]
    [InlineData("US", "US", "en")]
    [InlineData("JP", "US", "en")]
    public void Country_decides_site_and_language(string country, string site, string language)
    {
        Assert.Equal(site, Countries.SiteOf(country, Markets.Select(m => m.Country)));
        Assert.Equal(language, Languages.Of(country));
    }

    [Theory]
    [InlineData("CA", "QC", 14.975)]
    [InlineData("CA", "NS", 14)]
    [InlineData("BR", "MA", 23)]
    [InlineData("BR", "SP", 18)]
    [InlineData("ES", "CN", 7)]
    [InlineData("PT", "20", 18)]
    [InlineData("GB", null, 20)]
    [InlineData("IN", null, 18)]
    [InlineData("HK", null, 0)]
    public void Rates_by_region(string country, string? region, decimal rate) =>
        Assert.Equal(rate, World.Countries[country].RateIn(region));

    [Fact]
    public void Regions_are_complete()
    {
        Assert.Equal(27, World.Countries["BR"].Regions!.Count);
        Assert.Equal(13, World.Countries["CA"].Regions!.Count);
        Assert.All(World.Countries, c => Assert.InRange(c.Value.Rate, 0, 30));
    }

    [Theory]
    [InlineData("1,234.50", "en-US", 1234.50)]
    [InlineData("1.234,50", "pt-BR", 1234.50)]
    [InlineData("24,99", "de-DE", 24.99)]
    [InlineData("24.99", "de-DE", 24.99)]
    [InlineData("1.234", "de-DE", 1234)]
    [InlineData("24,99", "en-GB", 24.99)]
    [InlineData("1 234,5", "fr-FR", 1234.5)]
    [InlineData("1,234", "en-US", 1234)]
    [InlineData("1.234.567", "de-DE", 1234567)]
    public void Reads_amounts_of_every_country(string text, string culture, decimal value)
    {
        Assert.True(NumberText.TryRead(text, CultureInfo.GetCultureInfo(culture), out var read));
        Assert.Equal(value, read);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1.2.3x")]
    public void Refuses_what_is_no_amount(string text) => Assert.False(NumberText.TryRead(text, CultureInfo.GetCultureInfo("en-US"), out _));

    [Fact]
    public void Every_language_has_every_text()
    {
        var english = Languages.Load("de").Keys.Order().ToList();
        foreach (var language in Languages.All.Where(l => !l.StartsWith("en", StringComparison.Ordinal)))
        {
            var texts = Languages.Load(language);
            Assert.Equal(english, texts.Keys.Order());
            Assert.All(texts, t => Assert.Equal(Slots(t.Key), Slots(t.Value)));
        }
        Assert.Equal("Postage", Languages.Load("en-GB")["Shipping"]);

        static List<string> Slots(string text) => [.. Slot().Matches(text).Select(m => m.Value).Order()];
    }

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Slot();

    [Fact]
    public void Reads_the_European_VAT_list()
    {
        using var json = JsonDocument.Parse("""
            {"items":{"EE":[{"effective_from":"2025-07-01","rates":{"standard":24}},{"effective_from":"0000-01-01","rates":{"standard":20}},
              {"effective_from":"2028-01-01","rates":{"standard":30}}],"GB":[{"effective_from":"2011-01-04","rates":{"standard":99}}]}}
            """);
        var rates = VatRates.Read(json.RootElement, new DateOnly(2026, 12, 26));
        Assert.Equal(24m, rates["EE"]);
        var updated = World.With(rates, new DateOnly(2026, 12, 27));
        Assert.Equal((24m, 20m), (updated.Countries["EE"].Rate, updated.Countries["GB"].Rate));   // 99% is not believable
    }

    [Fact]
    public void Reads_Californias_rates()
    {
        var files = CaliforniaTax.ReadPage("""<a href="/taxes-and-fees/SalesTaxRates1-1-27.xlsx">x</a><a href="/taxes-and-fees/SalesTaxRates10-1-26.xlsx">y</a>""");
        Assert.Equal([new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 1)], files.Select(f => f.From));
        Assert.Equal("https://www.cdtfa.ca.gov/taxes-and-fees/SalesTaxRates10-1-26.xlsx", files[0].Url.ToString());

        using var xlsx = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "california-rates.xlsx"));
        var rates = CaliforniaTax.ReadRates(xlsx);
        Assert.Equal((8.75m, 7.75m, 8.625m), (rates["Sacramento"], rates["Sacramento County"], rates["San Francisco"]));
        var table = CaliforniaTax.Build("x", [(files[0].From, rates)], DataStore.LoadCaliforniaPlaces());
        Assert.Equal([8.75m, 7.25m, 8.75m], table.Find("96150", files[0].From)!);   // South Lake Tahoe and the county around it
    }
}

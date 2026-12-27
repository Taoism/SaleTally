using SaleTally.Core;

namespace SaleTally.Tests;

public class FeeTests
{
    private static readonly string Page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "selling-fees.html"));
    private static readonly FeeSchedule Fees = FeePageParser.Parse(Page, DateTimeOffset.UnixEpoch);

    private static SaleResult Sell(string category, SaleInput sale) =>
        Calculator.Calculate(sale, CategoryCatalog.RuleFor(Fees, category), Fees);

    [Fact]
    public void Smartphone_example_from_eBays_page()
    {
        var r = Sell("Cell Phones & Accessories > Cell Phones & Smartphones",
            new SaleInput { Price = 400, TaxPercent = 6, FreeListingsUsedUp = true });
        Assert.Equal(424m, r.BuyerPays);
        Assert.Equal(58.06m, r.FinalValueFee + r.PerOrderFee);
        Assert.Equal(58.41m, r.TotalFees);
        Assert.Equal(341.59m, r.YouKeep);
    }

    [Fact]
    public void Trading_card_example_from_eBays_page()
    {
        var r = Sell("Sports Mem, Cards & Fan Shop > Sports Trading Cards > Trading Card Singles",
            new SaleInput { Price = 9500, TaxPercent = 6, FreeListingsUsedUp = true });
        Assert.Equal(1054.55m, r.FinalValueFee + r.PerOrderFee);
        Assert.Equal(1058.90m, r.TotalFees + 4);   // eBay's example adds the $4 Bold upgrade
    }

    [Theory]
    [InlineData("Books & Magazines > Textbooks", 100, 15.30)]
    [InlineData("Music > CDs", 100, 15.30)]
    [InlineData("Music > Vinyl Records", 100, 13.60)]
    [InlineData("Coins & Paper Money > Coins: US", 100, 13.25)]
    [InlineData("Coins & Paper Money > Bullion > Gold", 8000, 560)]
    [InlineData("Clothing, Shoes & Accessories > Women > Women's Bags & Handbags", 2000, 300)]
    [InlineData("Clothing, Shoes & Accessories > Women > Women's Bags & Handbags", 2000.01, 180)]
    [InlineData("Collectibles > Comic Books & Memorabilia > Comics", 100, 13.25)]
    [InlineData("Toys & Hobbies > Collectible Card Games > CCG Individual Cards", 100, 13.25)]
    [InlineData("Toys & Hobbies > Puzzles", 100, 13.60)]
    [InlineData("Jewelry & Watches > Fine Jewelry > Rings", 5000, 750)]
    [InlineData("Jewelry & Watches > Watches, Parts & Accessories > Watches > Wristwatches", 8000, 587.50)]
    [InlineData("Business & Industrial > Heavy Equipment, Parts & Attachments > Heavy Equipment > Cranes", 20000, 475)]
    [InlineData("Business & Industrial > Heavy Equipment, Parts & Attachments > Heavy Equipment Attachments", 100, 13.60)]
    [InlineData("Musical Instruments & Gear > Guitars & Basses > Electric Guitars", 100, 6.70)]
    [InlineData("Collectibles > Art NFTs", 100, 5)]
    [InlineData("eBay Motors > Parts & Accessories > Boat Parts", 100, 13.60)]
    [InlineData("", 100, 13.60)]
    public void Each_category_gets_its_own_rate(string category, decimal price, decimal fee) =>
        Assert.Equal(fee, Sell(category, new SaleInput { Price = price }).FinalValueFee);

    [Fact]
    public void Expensive_sneakers_have_no_per_order_fee()
    {
        const string shoes = "Clothing, Shoes & Accessories > Men > Men's Shoes > Athletic Shoes";
        var cheap = Sell(shoes, new SaleInput { Price = 149.99m, FreeListingsUsedUp = true });
        var dear = Sell(shoes, new SaleInput { Price = 150, FreeListingsUsedUp = true });
        Assert.Equal((20.40m, 0.40m, 0.35m), (cheap.FinalValueFee, cheap.PerOrderFee, cheap.InsertionFee));
        Assert.Equal((12m, 0m, 0m), (dear.FinalValueFee, dear.PerOrderFee, dear.InsertionFee));
    }

    [Theory]
    [InlineData(10, 0, 0.30)]
    [InlineData(10, 1, 0.40)]    // the tax pushes the order over $10
    [InlineData(0, 0, 0)]
    public void Per_order_fee_depends_on_the_whole_order(decimal price, decimal tax, decimal fee) =>
        Assert.Equal(fee, Sell("", new SaleInput { Price = price, TaxPercent = tax }).PerOrderFee);

    [Fact]
    public void Everything_comes_off_what_you_keep()
    {
        var r = Sell("", new SaleInput
        {
            Price = 90, ShippingCharged = 10, ShippingCost = 8, TaxPercent = 10,
            AdPercent = 2, InternationalPercent = 1.65m, BelowStandard = true, FreeListingsUsedUp = true
        });
        Assert.Equal(10m, r.Tax);
        Assert.Equal(14.96m + 0.40m + 0.35m + 1.82m + 6.60m + 2.20m, r.TotalFees);
        Assert.Equal(100 - 8 - r.TotalFees, r.YouKeep);
    }

    [Fact]
    public void Same_page_reports_no_changes() =>
        Assert.Empty(FeePageParser.Parse(Page, DateTimeOffset.UnixEpoch).ChangesSince(Fees));

    [Fact]
    public void A_new_rate_is_noticed()
    {
        var changed = FeePageParser.Parse(Page.Replace("6.7% on total", "7.1% on total"), DateTimeOffset.UnixEpoch);
        var change = Assert.Single(changed.ChangesSince(Fees));
        Assert.Contains("Guitars", change);
        Assert.Contains("7.1%", change);
    }

    [Theory]
    [InlineData("6.7% on total amount", "6.7% on some other amount")]
    [InlineData("6.7% on total", "67% on total")]
    [InlineData("portion of the sale over $15,000", "portion of the sale over $16,000")]
    [InlineData("Final value fee %", "Something else")]
    [InlineData("the per order fee is $0.40", "the per order fee depends")]
    public void A_page_it_cannot_read_is_refused(string text, string replacement)
    {
        Assert.Contains(text, Page);
        Assert.Throws<FeePageException>(() => FeePageParser.Parse(Page.Replace(text, replacement), DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void A_robot_check_page_is_not_a_fee_page() =>
        Assert.False(FeePageParser.LooksLikeFeePage("<html><title>Security Measure | eBay</title></html>"));
}

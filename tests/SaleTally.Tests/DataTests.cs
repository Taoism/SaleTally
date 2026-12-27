using System.Text.Json;
using SaleTally.Core;

namespace SaleTally.Tests;

public class DataTests
{
    private static readonly DataStore Shipped = new(Path.Combine(Path.GetTempPath(), "saletally-none"));
    private static readonly CategoryCatalog Catalog = Shipped.LoadCategories();

    [Fact]
    public void Every_fee_row_matches_real_categories()
    {
        var fees = Shipped.LoadFees();
        var used = Catalog.Categories.Select(c => CategoryCatalog.RuleFor(fees, c.Path)).ToHashSet();
        var unused = fees.Rules.Where(r => !used.Contains(r)).ToList();
        // eBay's downloadable list has no NFT categories
        Assert.All(unused, r => Assert.Contains("NFT", r.Name));
    }

    [Theory]
    [InlineData("purse", "Women's Bags & Handbags")]
    [InlineData("sneakers", "Athletic Shoes")]
    [InlineData("vinyl", "Vinyl Records")]
    [InlineData("cookbook", "Cookbooks")]
    [InlineData("electric guitar", "Electric Guitars")]
    [InlineData("womens dress", "Dresses")]
    [InlineData("pokemon", "Collectible Card Games")]
    [InlineData("car parts", "Car & Truck Parts & Accessories")]
    public void Everyday_words_find_the_category(string typed, string expected) =>
        Assert.Contains(Catalog.Search(typed).Take(8), c => c.Path.Contains(expected));

    [Theory]
    [InlineData("purse", "Women's Bags & Handbags")]
    [InlineData("cookbook", "Cookbooks")]
    [InlineData("vinyl", "Vinyl Records")]
    [InlineData("cds", "CDs")]
    [InlineData("sneakers", "Athletic Shoes")]
    public void The_obvious_category_comes_first(string typed, string name) =>
        Assert.Equal(name, Catalog.Search(typed)[0].Name);

    [Fact]
    public void Shipped_fees_match_eBays_page()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "selling-fees.html"));
        Assert.Empty(FeePageParser.Parse(page, DateTimeOffset.Now).ChangesSince(Shipped.LoadFees()));
    }

    [Fact]
    public void Nonsense_finds_nothing() => Assert.Empty(Catalog.Search("qqqzzz"));

    [Theory]
    [InlineData("eBay Motors > Cars & Trucks", CategoryKind.Vehicle)]
    [InlineData("eBay Motors > Parts & Accessories > Boat Parts", CategoryKind.Normal)]
    [InlineData("Real Estate > Land", CategoryKind.RealEstate)]
    [InlineData("Books & Magazines > Cookbooks", CategoryKind.Normal)]
    public void Special_kinds_are_recognised(string path, CategoryKind kind) =>
        Assert.Equal(kind, CategoryCatalog.KindOf(path));

    [Fact]
    public void Reads_eBays_category_tree()
    {
        using var json = JsonDocument.Parse("""
            {"rootCategoryNode":{"category":{"categoryId":"0","categoryName":"Root"},"childCategoryTreeNodes":[
              {"category":{"categoryId":"1","categoryName":"Music"},"childCategoryTreeNodes":[
                {"category":{"categoryId":"2","categoryName":"CDs"},"leafCategoryTreeNode":true}]}]}}
            """);
        var paths = new List<string>();
        EbayCategoryClient.ReadTree(json.RootElement, paths);
        Assert.Equal(["Music > CDs"], paths);
    }

    [Fact]
    public void Reads_ZipTax_answer()
    {
        using var json = JsonDocument.Parse("""{"rCode":100,"results":[{"geoState":"CA","taxSales":0.0775},{"geoState":"CA","taxSales":0.0875},{"geoState":"CA","taxSales":0.08}]}""");
        Assert.Equal(new TaxRate("CA", 8m, 7.75m, 8.75m, TaxSource.Online), ZipTaxClient.Read(json.RootElement));
    }

    [Fact]
    public void Damaged_saved_files_are_ignored()
    {
        var folder = Directory.CreateTempSubdirectory("saletally-test-");
        try
        {
            foreach (var name in new[] { DataStore.FeesFile, DataStore.TaxFile, DataStore.CategoriesFile })
                File.WriteAllText(Path.Combine(folder.FullName, name), "{ broken");
            var store = new DataStore(folder.FullName);
            Assert.NotEmpty(store.LoadFees().Rules);
            Assert.True(store.LoadCategories().Categories.Count > 10000);
            Assert.NotNull(store.LoadTaxes());

            var newer = store.LoadFees() with { CheckedAt = DateTimeOffset.Now.AddDays(1), SmallOrderFee = 0.99m };
            store.SaveFees(newer);
            Assert.Equal(0.99m, store.LoadFees().SmallOrderFee);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}

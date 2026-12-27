using SaleTally.Core;

namespace SaleTally.Tests;

public class TaxTests
{
    private static readonly DateOnly Day = new(2026, 12, 26);
    private static readonly TaxTable Taxes = new DataStore(Path.Combine(Path.GetTempPath(), "saletally-none")).LoadTaxes();

    [Theory]
    [InlineData("10001", "NY")]
    [InlineData("90210", "CA")]
    [InlineData("02101", "MA")]
    [InlineData("06390", "NY")]
    [InlineData("73301", "TX")]
    [InlineData("20001", "DC")]
    [InlineData("99501", "AK")]
    [InlineData("09012", null)]   // military post
    [InlineData("00901", null)]   // Puerto Rico
    [InlineData("1234", null)]
    [InlineData("abcde", null)]
    public void Zip_belongs_to_state(string zip, string? state) => Assert.Equal(state, TaxTable.StateOf(zip));

    [Theory]
    [InlineData("97201", 0, TaxSource.StateWide)]       // Oregon: none
    [InlineData("02108", 6.25, TaxSource.StateWide)]
    [InlineData("75201", 8.2, TaxSource.StateAverage)]
    public void States_without_a_zip_file(string zip, decimal rate, TaxSource source)
    {
        var tax = Taxes.Find(zip, Day);
        Assert.Equal((rate, source), (tax.Percent, tax.Source));
    }

    [Fact]
    public void Reads_state_files()
    {
        var folder = Directory.CreateTempSubdirectory("saletally-test-");
        try
        {
            var rates = Path.Combine(folder.FullName, "XXR2027Q1DEC01.csv");
            var boundary = Path.Combine(folder.FullName, "XXB2027Q1DEC01.csv");
            File.WriteAllLines(rates,
            [
                "99,45,99,0.05,0.05,0,0,20000101,99991231",
                "99,00,001,0.01,0.01,0,0,20000101,20261231",
                "99,00,001,0.02,0.02,0,0,20270101,99991231",
                "99,01,00500,0.005,0.005,0,0,20000101,99991231",
                "99,63,777,0.0025,0.0025,0,0,20000101,99991231"
            ]);
            File.WriteAllLines(boundary,
            [
                "Z,19010101,99991231,,,,,,,,,,,,,,,11111,,11112,,X,99,99,001,,,,,,,",
                "4,19010101,99991231,,,,,,,,,,,,,,,11111,0001,11111,0099,X,99,99,001,00500,,,,,,",
                "4,19010101,99991231,,,,,,,,,,,,,,,11111,0100,11111,0109,X,99,99,001,00500,,,,st,777,63",
                "4,19010101,20101231,,,,,,,,,,,,,,,11111,0200,11111,9999,X,99,99,,,,,,,,"
            ]);
            var table = StateTaxFiles.Build(rates, boundary, Day);
            Assert.Equal([6.5m, 6.5m, 6.75m], table.Find("11111", Day)!);
            Assert.Equal([6m, 6m, 6m], table.Find("11112", Day)!);
            Assert.Equal(7.5m, table.Find("11111", new DateOnly(2027, 1, 1))![0]);
            Assert.Null(table.Find("22222", Day));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("94601", 10.75)]   // Oakland
    [InlineData("94102", 8.625)]   // San Francisco
    [InlineData("90001", 10.25)]   // mostly outside any city, so the rate of Los Angeles County
    [InlineData("98101", 10.55)]   // Seattle
    [InlineData("66044", 9.35)]    // Lawrence, KS
    [InlineData("43215", 8)]       // Columbus: transit tax is only on the street address lines
    [InlineData("30303", 8.9)]     // Atlanta
    [InlineData("37201", 9.75)]    // Nashville
    [InlineData("57104", 6.2)]     // Sioux Falls
    [InlineData("46204", 7)]       // Indianapolis
    public void Known_cities(string zip, decimal rate)
    {
        var tax = Taxes.Find(zip, Day);
        Assert.Equal((rate, TaxSource.OfficialZip), (tax.Percent, tax.Source));
    }

    [Fact]
    public void Reads_the_file_listing()
    {
        var files = StateTaxFiles.ReadListing("""<A HREF="/x/KSB2027Q1DEC18.zip">KSB2027Q1DEC18.zip</A><br><A HREF="/x/KYR.csv">KYR2012Q4Aug13.csv</A><A HREF="/">[To Parent Directory]</A>""");
        Assert.Equal("KSB2027Q1DEC18.zip", files["KS"]);
        Assert.Equal("KYR2012Q4Aug13.csv", files["KY"]);
        Assert.Equal(2, files.Count);
    }

    [Fact]
    public void Next_quarter() => Assert.Equal(new DateOnly(2027, 1, 1), StateTaxFiles.NextQuarter(Day));
}

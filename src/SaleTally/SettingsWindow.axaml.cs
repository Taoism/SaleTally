using System.Globalization;
using Avalonia.Controls;
using SaleTally.Core;
using static SaleTally.Loc;

namespace SaleTally;

public sealed partial class SettingsWindow : Window
{
    private static readonly string[] Themes = ["System", "Light", "Dark"];
    private readonly WorldTax? _world;

    public bool Saved { get; private set; }
    public bool CheckFeesRequested { get; private set; }

    public SettingsWindow()
    {
        InitializeComponent();
        Loc.Translate(this);
    }

    public SettingsWindow(AppSettings settings, Updater updater, WorldTax world, string home, string feeStatus, int categoryCount) : this()
    {
        _world = world;
        ThemeBox.SelectedIndex = Math.Max(0, Array.IndexOf(Themes, settings.Theme));
        AppIdBox.Text = settings.EbayAppId;
        CertIdBox.Text = AppSettings.Unprotect(settings.EbayCertIdProtected);
        ZipTaxBox.Text = AppSettings.Unprotect(settings.ZipTaxKeyProtected);
        ZipBox.Text = settings.Zip;
        BusinessButton.IsChecked = settings.Business;
        PrivateButton.IsChecked = !settings.Business;
        VatBox.IsChecked = settings.VatRegistered;

        CountryBox.ItemsSource = Setup.CountryChoices(world);
        Select(CountryBox, home);
        SiteBox.ItemsSource = SiteChoices();
        Select(SiteBox, settings.Site);
        LanguageBox.ItemsSource = LanguageChoices();
        Select(LanguageBox, settings.Language);
        ShowForCountry();
        Select(RegionBox, settings.Region);
        CountryBox.SelectionChanged += (_, _) => OnCountryChanged();
        SiteBox.SelectionChanged += (_, _) => ShowSellerKinds();

        FeeInfo.Text = feeStatus;
        FeesButton.Content = Setup.MarketOf(settings, home) is null ? T("Check eBay's fees now") : T("Open eBay's page");
        CategoryInfo.Text = T("{0} categories.", categoryCount.ToString("N0", Culture)) + " " + updater.CategoryStatus;
        TaxInfo.Text = updater.TaxStatus;

        CancelButton.Click += (_, _) => Close();
        FeesButton.Click += (_, _) =>
        {
            CheckFeesRequested = true;
            Close();
        };
        TestEbayButton.Click += async (_, _) =>
        {
            EbayResult.Text = T("Testing…");
            EbayResult.Text = await updater.TestEbayAsync(AppIdBox.Text ?? "", CertIdBox.Text ?? "") ?? T("It works.");
        };
        TestZipButton.Click += async (_, _) =>
        {
            ZipResult.Text = T("Testing…");
            var rate = await updater.LookUpZipAsync("90210", ZipTaxBox.Text ?? "", CancellationToken.None);
            ZipResult.Text = rate is null ? T("ZipTax did not accept this key.") : T("It works.") + $" 90210: {Percent(rate.Percent)}";
        };
        SaveButton.Click += (_, _) => Save(settings);
    }

    private string Country => Code(CountryBox) ?? "US";

    private static string? Code(ComboBox box) => (box.SelectedItem as Choice)?.Code;

    private static void Select(ComboBox box, string? code) =>
        box.SelectedItem = box.Items.OfType<Choice>().FirstOrDefault(c => c.Code == code) ?? box.Items.OfType<Choice>().FirstOrDefault();

    private List<Choice> SiteChoices()
    {
        var usual = Setup.UsualSite(Country);
        var names = Setup.Markets.ToDictionary(m => m.Country, m => m.Site);
        names["US"] = "eBay.com";
        return [new Choice(null, T("Usual one ({0})", names[usual])), .. names.OrderBy(n => n.Value).Select(n => new Choice(n.Key, n.Value))];
    }

    private List<Choice> LanguageChoices() =>
    [
        new Choice(null, T("Same as country ({0})", LanguageName(Languages.Of(Country)))),
        .. Languages.All.Select(l => new Choice(l, LanguageName(l))).OrderBy(l => l.Text)
    ];

    private static string LanguageName(string language)
    {
        var name = CultureInfo.GetCultureInfo(language == "en" ? "en-US" : language).NativeName;
        return char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
    }

    private void OnCountryChanged()
    {
        // a new country starts with its own site and language
        SiteBox.ItemsSource = SiteChoices();
        SiteBox.SelectedIndex = 0;
        LanguageBox.ItemsSource = LanguageChoices();
        LanguageBox.SelectedIndex = 0;
        ShowForCountry();
    }

    private void ShowForCountry()
    {
        if (_world is null)
            return;
        var tax = _world.Countries[Country];
        ZipPanel.IsVisible = Country == "US";
        RegionPanel.IsVisible = tax.Regions is not null;
        RegionBox.ItemsSource = tax.Regions is null ? null : Setup.RegionChoices(tax);
        RegionBox.SelectedIndex = tax.Regions is null ? -1 : 0;
        // where tax is added at checkout, eBay hands it in and there is nothing to register for here
        VatBox.IsVisible = tax.Rate > 0 && Countries.ModeFor(Country, Country) == TaxMode.Included;
        ShowSellerKinds();
    }

    private void ShowSellerKinds()
    {
        var site = Code(SiteBox) ?? Setup.UsualSite(Country);
        var market = Setup.Markets.FirstOrDefault(m => m.Country == site);
        SellerPanel.IsVisible = market?.Business is not null;
        PrivateButton.Content = T(market?.PrivateLabel ?? "Private seller");
        BusinessButton.Content = T(market?.BusinessLabel ?? "Business seller");
    }

    private void Save(AppSettings settings)
    {
        settings.Theme = Themes[Math.Max(0, ThemeBox.SelectedIndex)];
        settings.Country = Country;
        settings.Site = Code(SiteBox);
        settings.Language = Code(LanguageBox);
        settings.Region = Code(RegionBox);
        settings.Zip = string.IsNullOrWhiteSpace(ZipBox.Text) ? null : ZipBox.Text.Trim();
        settings.Business = SellerPanel.IsVisible && BusinessButton.IsChecked == true;
        settings.VatRegistered = VatBox.IsVisible && VatBox.IsChecked == true;
        var id = string.IsNullOrWhiteSpace(AppIdBox.Text) ? null : AppIdBox.Text.Trim();
        if (id != settings.EbayAppId || CertIdBox.Text != AppSettings.Unprotect(settings.EbayCertIdProtected))
            settings.CategoriesChecked = default;   // new key: check right away
        settings.EbayAppId = id;
        settings.EbayCertIdProtected = AppSettings.Protect(CertIdBox.Text);
        settings.ZipTaxKeyProtected = AppSettings.Protect(ZipTaxBox.Text);
        settings.Save();
        App.ApplyTheme(settings.Theme);
        Saved = true;
        Close();
    }
}

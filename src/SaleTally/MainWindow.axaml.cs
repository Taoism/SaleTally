using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SaleTally.Core;
using static SaleTally.Loc;

namespace SaleTally;

/// <summary>An entry of a drop-down list: shows the text, remembers the code.</summary>
public sealed record Choice(string? Code, string Text)
{
    public override string ToString() => Text;
}

public sealed partial class MainWindow : Window
{
    private const string UnitedStates = "US";
    private static readonly string UsHelpPage = "https://www.ebay.com/help/selling/fees-credits-invoices/selling-fees?id=4822";

    private readonly AppSettings _settings;
    private readonly DataStore _store = new(AppSettings.Folder);
    private readonly Updater _updater;
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, TaxRate> _onlineRates = [];
    private readonly string _home;
    /// <summary>The eBay site; null for ebay.com, whose fees come from eBay's own page.</summary>
    private readonly Market? _market;
    private FeeSchedule _fees;
    private CategoryCatalog _categories;
    private TaxTable _taxes;
    private WorldTax _world;

    public MainWindow() : this(new AppSettings())
    {
    }

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        _world = _store.LoadWorldTax();
        _home = Setup.CountryOf(settings, _world);
        _market = Setup.MarketOf(settings, _home);
        Loc.Use(settings.Language ?? Languages.Of(_home), _home, _market?.Currency ?? "USD");

        InitializeComponent();
        Loc.Translate(this);
        foreach (var unit in new[] { PriceUnit, ShippingChargedUnit, ShippingCostUnit })
            unit.Text = CurrencySymbol;
        _fees = _market?.FeesFor(settings.Business) ?? _store.LoadFees();
        _categories = _market?.Catalog(_fees) ?? _store.LoadCategories();
        _taxes = _store.LoadTaxes();
        _updater = new Updater(_store, settings);
        BelowStandard.IsVisible = _fees.BelowStandardPercent > 0;
        FreeListingsUsed.IsVisible = _fees.Rules.Any(r => r.Insertion is { Amount: > 0, FreeListings: > 0 });

        RestorePlace();
        CountryBox.ItemsSource = Setup.CountryChoices(_world);
        SelectHome();
        ConnectInputs();
        Opened += OnOpened;
        Closing += (_, _) => SaveOnClose();
        Closed += (_, _) => _closing.Dispose();

        ShowStatus();
        Recalculate();
        _ = LookUpAsync(OwnZip);
    }

    private void ConnectInputs()
    {
        CategoryBox.AsyncPopulator = (text, _) => Task.FromResult<IEnumerable<object>>(_categories.Search(text ?? ""));
        CategoryBox.ItemSelector = (_, item) => ((Category)item).Name;
        CategoryBox.SelectionChanged += (_, _) => Recalculate();
        CategoryBox.TextChanged += (_, _) => Recalculate();
        foreach (var box in new[] { PriceBox, ShippingChargedBox, ShippingCostBox, AdBox, OwnFeeBox })
            box.TextChanged += (_, _) => Recalculate();
        ZipBox.TextChanged += async (_, _) =>
        {
            Recalculate();
            await LookUpAsync(Zip);
        };
        CountryBox.SelectionChanged += (_, _) =>
        {
            ShowRegions();
            Recalculate();
        };
        RegionBox.SelectionChanged += (_, _) => Recalculate();
        foreach (var check in new[] { FreeListingsUsed, BelowStandard })
            check.IsCheckedChanged += (_, _) => Recalculate();
        StartOverButton.Click += (_, _) => StartOver();
        SettingsButton.Click += OnSettings;
        CheckFeesButton.Click += async (_, _) => await CheckFeesAsync();
        SpecialButton.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(UsHelpPage));
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        CategoryBox.Focus();
        // a program left open for days keeps checking
        var timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        timer.Tick += async (_, _) => await RunUpdatesAsync();
        timer.Start();
        Closed += (_, _) => timer.Stop();
        await RunUpdatesAsync();
    }

    private async Task RunUpdatesAsync()
    {
        ShowStatus();
        await _updater.RunAsync(_taxes, _world, OnTaxesUpdated, OnWorldUpdated, OnCategoriesUpdated, _closing.Token);
        ShowStatus();
    }

    private void OnTaxesUpdated(TaxTable taxes) => Dispatcher.UIThread.Post(() =>
    {
        _taxes = taxes;
        Recalculate();
    });

    private void OnWorldUpdated(WorldTax world) => Dispatcher.UIThread.Post(() =>
    {
        _world = world;
        Recalculate();
    });

    private void OnCategoriesUpdated(CategoryCatalog categories) => Dispatcher.UIThread.Post(() =>
    {
        if (_market is null)
            _categories = categories;
    });

    /// <summary>Opens where the window was closed, as big as it was, unless that screen is gone.</summary>
    private void RestorePlace()
    {
        var screen = _settings is { WindowX: { } x, WindowY: { } y } ? Screens.ScreenFromPoint(new PixelPoint(x + 100, y + 20)) : null;
        var area = (screen ?? Screens.Primary)?.WorkingArea.Size.ToSize((screen ?? Screens.Primary)!.Scaling);
        if (_settings is { WindowWidth: { } width, WindowHeight: { } height })
        {
            // never bigger than the screen, which may be a smaller one than last time
            Width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, area?.Width ?? width));
            Height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, area?.Height ?? height));
        }
        if (screen is null)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(_settings.WindowX!.Value, _settings.WindowY!.Value);
        }
        if (_settings.Maximized)
            WindowState = WindowState.Maximized;
    }

    /// <summary>A maximized or minimized window keeps the size and place it had before.</summary>
    public void RememberPlace()
    {
        if (WindowState != WindowState.Minimized)
            _settings.Maximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Normal)
            return;
        (_settings.WindowX, _settings.WindowY) = (Position.X, Position.Y);
        (_settings.WindowWidth, _settings.WindowHeight) = (ClientSize.Width, ClientSize.Height);
    }

    private void SaveOnClose()
    {
        _closing.Cancel();
        RememberPlace();
        _settings.Save();
    }

    private void ShowStatus()
    {
        var day = _market?.CheckedOn.ToDateTime(TimeOnly.MinValue) ?? _fees.CheckedAt.LocalDateTime;
        StatusText.Text = _market is null
            ? T("{0} fees, checked {1}", "eBay.com", LongDate(day))
            : T("{0} fees from published guides, checked {1}", _market.Site, LongDate(day));
        var days = (int)(DateTime.Now - day).TotalDays;
        FeeBanner.IsVisible = _market is null ? days >= 7 : _market.Certainty == FeeCertainty.Unsure || days >= 120;
        FeeBannerText.Text = _market is null
            ? T("It has been {0} days since we checked eBay's fees. It only takes a moment.", days)
            : T("These fees come from published guides and may be a little off. You can compare them with eBay's page.");
        CheckFeesButton.Content = _market is null ? T("Check now") : T("Open eBay's page");
    }

    private async Task CheckFeesAsync()
    {
        if (_market is not null)
        {
            await Launcher.LaunchUriAsync(_market.HelpPageFor(_settings.Business));
            return;
        }
        var window = new FeeCheckWindow(_fees);
        await window.ShowDialog(this);
        if (window.Result is not { } fees)
            return;
        _fees = fees;
        _store.SaveFees(fees);
        ShowStatus();
        Recalculate();
    }

    private async void OnSettings(object? sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_settings, _updater, _world, _home, StatusText.Text ?? "", _categories.Categories.Count);
        await window.ShowDialog(this);
        if (window.CheckFeesRequested)
            await CheckFeesAsync();
        else if (window.Saved)
            App.Restart(this, _settings);
    }

    private void StartOver()
    {
        CategoryBox.SelectedItem = null;
        foreach (var box in new[] { PriceBox, ShippingChargedBox, ShippingCostBox, AdBox, OwnFeeBox, ZipBox })
            box.Text = "";
        CategoryBox.Text = "";
        foreach (var check in new[] { FreeListingsUsed, BelowStandard })
            check.IsChecked = false;
        SelectHome();
        CategoryBox.Focus();
    }

    private string Buyer => (CountryBox.SelectedItem as Choice)?.Code ?? _home;

    private void SelectHome()
    {
        CountryBox.SelectedItem = CountryBox.Items.OfType<Choice>().FirstOrDefault(c => c.Code == _home);
        ShowRegions();
    }

    private void ShowRegions()
    {
        var regions = _world.Countries.GetValueOrDefault(Buyer)?.Regions;
        ZipPanel.IsVisible = Buyer == UnitedStates;
        RegionPanel.IsVisible = regions is not null;
        RegionBox.ItemsSource = regions is null ? null : Setup.RegionChoices(_world.Countries[Buyer]);
        var own = Buyer == _home ? _settings.Region : null;
        RegionBox.SelectedItem = RegionBox.Items.OfType<Choice>().FirstOrDefault(c => c.Code == own);
    }

    /// <summary>The first five digits; a ZIP+4 is fine too.</summary>
    private static string FirstFive(string? text) => (text ?? "").Trim() is { Length: >= 5 } zip ? zip[..5] : "";

    private string Zip => FirstFive(ZipBox.Text);

    /// <summary>The seller's own ZIP code, used while the buyer's is unknown.</summary>
    private string OwnZip => _home == UnitedStates ? FirstFive(_settings.Zip) : "";

    /// <summary>Asks ZipTax about a ZIP code that has only a state average, when there is a key.</summary>
    private async Task LookUpAsync(string zip)
    {
        if (_onlineRates.ContainsKey(zip) || FindTax(zip).Source != TaxSource.StateAverage)
            return;
        if (await _updater.LookUpZipAsync(zip, _closing.Token) is { } rate)
        {
            _onlineRates[zip] = rate;
            Recalculate();
        }
    }

    private TaxRate FindTax(string zip) =>
        _onlineRates.GetValueOrDefault(zip) ?? _taxes.Find(zip, DateOnly.FromDateTime(DateTime.Today));

    private void Recalculate()
    {
        var path = (CategoryBox.SelectedItem as Category)?.Path;
        var kind = path is null || _market is not null ? CategoryKind.Normal : CategoryCatalog.KindOf(path);
        SpecialPanel.IsVisible = kind != CategoryKind.Normal;
        ResultPanel.IsVisible = kind == CategoryKind.Normal;
        SpecialText.Text = T("eBay has separate fees for vehicles and real estate, so SaleTally can't work this one out. Vehicle parts work fine.");

        var rule = CategoryCatalog.RuleFor(_fees, path);
        ShowCategoryHint(path, rule);
        var country = _world.Countries.GetValueOrDefault(Buyer) ?? new CountryTax(0, "VAT");
        var mode = Countries.ModeFor(_home, Buyer);
        var tax = Buyer == UnitedStates ? ShowZipTax() : ShowCountryTax(country, mode);

        var ok = true;
        var own = Read(OwnFeeBox, 100, ref ok);
        var sale = new SaleInput
        {
            Price = Read(PriceBox, 10_000_000, ref ok),
            ShippingCharged = Read(ShippingChargedBox, 1_000_000, ref ok),
            ShippingCost = Read(ShippingCostBox, 1_000_000, ref ok),
            AdPercent = Read(AdBox, 100, ref ok),
            OwnFeePercent = string.IsNullOrWhiteSpace(OwnFeeBox.Text) ? null : own,
            TaxPercent = tax,
            TaxMode = mode,
            TaxIsPartOfPrice = country.PartOfPrice,
            VatRegistered = _settings.VatRegistered,
            InternationalPercent = Market.InternationalPercent(_fees, _market?.Country ?? UnitedStates, Buyer),
            FreeListingsUsedUp = FreeListingsUsed.IsChecked == true,
            BelowStandard = BelowStandard.IsChecked == true
        };
        ShowResult(ok ? Calculator.Calculate(sale, rule, _fees) : null, sale, Setup.TaxName(Buyer, country));
    }

    private void ShowCategoryHint(string? path, FeeRule rule)
    {
        var typed = !string.IsNullOrWhiteSpace(CategoryBox.Text);
        CategoryHint.Classes.Set("warn", typed && path is null);
        CategoryHint.Text = path is not null ? path + "\n" + T("eBay's fee: {0}", Setup.Describe(rule))
            : typed ? T("Pick the closest match from the list to get the right fee.")
            : T("Not sure? Leave it empty. For most things eBay's fee is {0}.", Setup.Describe(rule));
    }

    private decimal ShowCountryTax(CountryTax country, TaxMode mode)
    {
        var region = (RegionBox.SelectedItem as Choice)?.Code;
        var rate = country.RateIn(region);
        var place = country.Regions?.FirstOrDefault(r => r.Code == region)?.Name ?? CountryName(Buyer);
        ZipHint.Classes.Set("warn", false);
        var tax = $"{place}: {Setup.TaxName(Buyer, country)} {Percent(rate)}. ";
        ZipHint.Text = rate == 0 ? T("{0} has no sales tax or VAT.", place) : tax + mode switch
        {
            TaxMode.Added => T("eBay adds it to what the buyer pays."),
            TaxMode.AtCustoms => T("The buyer pays it on delivery, not through eBay."),
            _ => _settings.VatRegistered
                ? T("It is already in your price.")
                : T("It is already in the price. You only owe it if you are registered for it.")
        };
        return rate;
    }

    private decimal ShowZipTax()
    {
        ZipHint.Classes.Set("warn", false);
        var typed = (ZipBox.Text ?? "").Trim();
        var zip = typed.Length < 5 ? OwnZip : Zip;
        var average = Percent(_taxes.UsAverage);
        if (zip.Length == 0)
        {
            ZipHint.Text = T("Using the US average sales tax, {0}.", average);
            return _taxes.UsAverage;
        }
        var tax = FindTax(zip);
        if (tax.Source == TaxSource.None)
        {
            ZipHint.Classes.Set("warn", true);
            ZipHint.Text = T("{0} doesn't look like a US ZIP code. Using the US average, {1}.", zip, average);
            return _taxes.UsAverage;
        }
        var state = StateNames.Of(tax.State);
        var own = typed.Length < 5 ? T("Using your own ZIP code, {0}.", zip) + " " : "";
        var range = tax.High > tax.Low ? " " + T("Parts of this ZIP code are {0} to {1}.", Percent(tax.Low), Percent(tax.High)) : "";
        ZipHint.Text = own + tax switch
        {
            { Percent: 0 } => T("{0} has no sales tax or VAT.", state),
            { Source: TaxSource.StateAverage } => T("{0} sales tax: about {1} (state average; towns differ a little).", state, Percent(tax.Percent)),
            _ => T("{0} sales tax: {1}.", state, Percent(tax.Percent)) + range
        };
        return tax.Percent;
    }

    private static decimal Read(TextBox box, decimal max, ref bool ok)
    {
        var text = (box.Text ?? "").Replace(CurrencySymbol, "").Replace("$", "").Replace("%", "").Trim();
        var good = text.Length == 0;
        var value = 0m;
        if (!good)
            good = NumberText.TryRead(text, Culture, out value) && value <= max;
        if (good)
            DataValidationErrors.ClearErrors(box);
        else
            DataValidationErrors.SetErrors(box, [T("Please type a number, like {0}", 24.99m)]);
        ok &= good;
        return good ? value : 0;
    }

    private void ShowResult(SaleResult? r, SaleInput sale, string taxName)
    {
        Breakdown.Children.Clear();
        if (r is null || r.Received == 0)
        {
            KeepLabel.Text = T("You keep");
            SetKeep(Money(0), "TextBrush");
            KeepHint.Text = r is null ? T("One of the numbers needs fixing.") : T("Type a selling price to see what you'll make.");
            return;
        }
        KeepLabel.Text = r.YouKeep < 0 ? T("You would lose") : T("You keep");
        SetKeep(Money(Math.Abs(r.YouKeep)), r.YouKeep < 0 ? "WarnBrush" : "AccentBrush");
        KeepHint.Text = r.TotalFees == 0
            ? T("eBay takes nothing from this sale.")
            : T("eBay takes {0}, which is {1} of the sale.", Money(r.TotalFees), Percent(Math.Round(100 * r.TotalFees / r.Received, 1)));

        Heading(T("The buyer pays"));
        Row(T("Item"), sale.Price);
        Row(T("Shipping"), sale.ShippingCharged, skipZero: true);
        if (sale.TaxMode == TaxMode.Added)
            Row(T("{0} (goes to the government, not you)", $"{taxName} {Percent(sale.TaxPercent)}"), r.Tax, skipZero: true);
        Row(T("Buyer Protection fee (eBay keeps it)"), r.BuyerFee, skipZero: true);
        Row(T("Total"), r.BuyerPays, bold: true);
        if (sale.TaxMode == TaxMode.AtCustoms)
            Row(T("{0} on delivery, about", taxName), r.Tax, skipZero: true);

        Heading(T("eBay takes"));
        Row(sale.TaxMode == TaxMode.Added && r.Tax > 0 ? T("Selling fee (eBay counts the tax too)") : T("Selling fee"), r.FinalValueFee);
        Row(T("Per-order fee"), r.PerOrderFee, skipZero: true);
        Row(T("Regulatory fee"), r.RegulatoryFee, skipZero: true);
        Row(T("Listing fee"), r.InsertionFee, skipZero: true);
        Row(T("Ad fee"), r.AdFee, skipZero: true);
        Row(T("International fee"), r.InternationalFee, skipZero: true);
        Row(T("Below Standard fee"), r.BelowStandardFee, skipZero: true);
        Row(r.VatOnFees < 0 ? T("Tax on the fees, which you get back") : T("Tax on the fees"), r.VatOnFees, skipZero: true);
        Row(T("Total"), r.TotalFees, bold: true);

        if (r.ShippingCost + r.TaxOwed > 0)
        {
            Heading(T("Your costs"));
            Row(T("Shipping"), r.ShippingCost, skipZero: true);
            Row(T("{0} you owe the tax office", $"{taxName} {Percent(sale.TaxPercent)}"), r.TaxOwed, skipZero: true);
        }
    }

    private void SetKeep(string text, string brush)
    {
        KeepText.Text = text;
        AutomationProperties.SetName(KeepText, $"{KeepLabel.Text} {text}");
        KeepText[!TextBlock.ForegroundProperty] = this.GetResourceObservable(brush).ToBinding();
    }

    private void Heading(string text) =>
        Breakdown.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });

    private void Row(string label, decimal amount, bool skipZero = false, bool bold = false)
    {
        if (skipZero && amount == 0)
            return;
        var weight = bold ? FontWeight.SemiBold : FontWeight.Normal;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(new TextBlock { Text = label, FontWeight = weight });
        var value = new TextBlock { Text = Money(amount), FontWeight = weight, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        Breakdown.Children.Add(row);
    }
}

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using SaleTally.Core;

namespace SaleTally;

/// <summary>
/// Shows eBay's own fee page and reads the fees from what is on screen. eBay does not allow programs to
/// fetch its pages by themselves, so this only ever opens because someone clicked the button.
/// </summary>
public sealed partial class FeeCheckWindow : Window
{
    private readonly FeeSchedule? _current;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _reading;

    /// <summary>The fees that were read, or null when the page never showed them.</summary>
    public FeeSchedule? Result { get; private set; }

    public FeeCheckWindow()
    {
        InitializeComponent();
        Loc.Translate(this);
    }

    public FeeCheckWindow(FeeSchedule current) : this()
    {
        _current = current;
        // SALETALLY_FEE_PAGE lets tests use a saved copy instead of eBay
        var page = Environment.GetEnvironmentVariable("SALETALLY_FEE_PAGE") is { Length: > 0 } test
            ? test
            : "https://www.ebay.com/help/selling/fees-credits-invoices/selling-fees?id=4822";
        // the browser would otherwise keep its files next to the program, which may be read-only
        Browser.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
                windows.UserDataFolder = Path.Combine(AppSettings.Folder, "Browser");
        };
        DoneButton.Click += (_, _) => Close();
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += async (_, _) => await ReadPageAsync();
        Opened += (_, _) =>
        {
            Browser.Navigate(new Uri(page));
            _timer.Start();
        };
    }

    private async Task ReadPageAsync()
    {
        if (_reading || _current is null)
            return;
        _reading = true;
        try
        {
            var html = Unquote(await Browser.InvokeScript("document.documentElement.outerHTML") ?? "");
            if (!FeePageParser.LooksLikeFeePage(html))
                return;
            _timer.Stop();
            Finish(FeePageParser.Parse(html, DateTimeOffset.Now), _current);
        }
        catch (FeePageException e)
        {
            _timer.Stop();
            Headline.Text = Loc.T("eBay changed its fee page");
            Details.Text = Loc.T("SaleTally needs an update to read it. Your current fees stay in use.") + $" ({e.Message})";
            DoneButton.Content = Loc.T("Close");
        }
        catch (Exception e) when (e is InvalidOperationException or TaskCanceledException)
        {
            // the browser is still starting or changing pages: the next tick tries again
        }
        finally
        {
            _reading = false;
        }
    }

    private void Finish(FeeSchedule read, FeeSchedule current)
    {
        var changes = read.ChangesSince(current);
        Result = changes.Count == 0 ? read with { ChangedAt = current.ChangedAt } : read;
        Headline.Text = changes.Count == 0 ? Loc.T("All good. The fees are the same as before.") : Loc.T("eBay changed its fees. SaleTally is using the new ones.");
        Details.Text = changes.Count == 0 ? Loc.T("Nothing else to do.") : string.Join("\n", changes);
        DoneButton.Content = Loc.T("Done");
        DoneButton.Classes.Add("main");
    }

    /// <summary>Some browser engines return script results as a JSON string.</summary>
    private static string Unquote(string text)
    {
        if (!text.StartsWith('"'))
            return text;
        try
        {
            return JsonSerializer.Deserialize<string>(text) ?? "";
        }
        catch (JsonException)
        {
            return text;
        }
    }
}

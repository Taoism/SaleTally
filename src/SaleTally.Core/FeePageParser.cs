using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace SaleTally.Core;

/// <summary>The page is not the fee page, or eBay rewrote it in a way this version cannot read.</summary>
public sealed class FeePageException(string message) : Exception(message);

/// <summary>
/// Reads eBay's "Selling fees" help page. Strict on purpose: a sentence it does not understand
/// rejects the whole page, so a rewritten page can never put wrong numbers in the calculator.
/// </summary>
public static partial class FeePageParser
{
    private const string Money = @"\$([\d,]+(?:\.\d+)?)";
    private const int Timeout = 2000;

    [GeneratedRegex(@"\s+", RegexOptions.None, Timeout)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"For orders " + Money + @" or less the per order fee is " + Money + @", for orders over " + Money + @" the per order fee is " + Money, RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex PerOrder();

    [GeneratedRegex(@"This fee is calculated as ([\d.]+)% of the total amount of the sale", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex International();

    [GeneratedRegex(@"evaluated as Below Standard for the US.{0,200}?additional ([\d.]+)%", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex BelowStandard();

    [GeneratedRegex(@"^([\d.]+)% on total amount of the sale(?: up to " + Money + @")?(?:,? calculated per item)?\.?$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex FirstPortion();

    [GeneratedRegex(@"^([\d.]+)% on the portion of the sale over " + Money + @"(?: up to " + Money + @")?(?:,? calculated per item)?\.?$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex NextPortion();

    [GeneratedRegex(@"^([\d.]+)% if total amount of the sale is (over |less than )?" + Money + @"( or less| or more)?(?:,? calculated per item)?\.?( The per order fee is not charged\.?)?$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Bracket();

    [GeneratedRegex(@"^First ([\d,]+) listings free per month, then " + Money + @" per listing$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex FreeThenPaid();

    [GeneratedRegex(@"^Free if starting price is " + Money + @" or more", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex FreeFrom();

    [GeneratedRegex(@"^" + Money + "$", RegexOptions.None, Timeout)]
    private static partial Regex JustMoney();

    [GeneratedRegex(@"^Select (.+) categories:$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex SelectGroup();

    [GeneratedRegex(@"^(.*?)\s*\(except (.+?)(?: categories)?\)$", RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Except();

    public static FeeSchedule Parse(string html, DateTimeOffset now)
    {
        var document = new HtmlParser().ParseDocument(html);
        var table = document.QuerySelectorAll("table").FirstOrDefault(IsFeeTable)
            ?? throw new FeePageException("This page does not have eBay's fee table on it.");
        foreach (var junk in document.QuerySelectorAll("script, style, .g-hdn, .clipped"))
            junk.Remove();
        var text = Clean(document.Body?.TextContent ?? "");

        var order = Find(PerOrder(), text, "the per-order fee");
        if (Number(order.Groups[1]) != Number(order.Groups[3]))
            throw new FeePageException("eBay changed how the per-order fee works.");

        var rules = ReadRules(table);
        if (rules.Count(r => r.IsDefault) != 1 || rules.Count < 5)
            throw new FeePageException("eBay's fee table looks incomplete.");

        return new FeeSchedule(now, now,
            OrderThreshold: Number(order.Groups[1]),
            SmallOrderFee: Number(order.Groups[2]),
            LargeOrderFee: Number(order.Groups[4]),
            InternationalPercent: Percentage(Find(International(), text, "the international fee").Groups[1]),
            BelowStandardPercent: Percentage(Find(BelowStandard(), text, "the Below Standard fee").Groups[1]),
            rules);
    }

    /// <summary>True when the page holds the fee table (rather than a sign-in or "are you human" page).</summary>
    public static bool LooksLikeFeePage(string html) =>
        html.Contains("Final value fee % + per order fee", StringComparison.OrdinalIgnoreCase);

    private static bool IsFeeTable(IElement table)
    {
        var head = Clean(table.QuerySelector("tr")?.TextContent ?? "");
        return head.Contains("Category", StringComparison.OrdinalIgnoreCase)
            && head.Contains("Final value fee %", StringComparison.OrdinalIgnoreCase);
    }

    private static List<FeeRule> ReadRules(IElement table)
    {
        var rules = new List<FeeRule>();
        InsertionFee? shared = null;   // an insertion fee cell can span several rows
        var sharedRows = 0;
        foreach (var row in table.QuerySelectorAll("tr").Skip(1))
        {
            var cells = row.Children.Where(c => c.LocalName is "td" or "th").ToList();
            if (cells.Count == 3)
            {
                shared = ReadInsertion(Clean(cells[1].TextContent), rules.FirstOrDefault(r => r.IsDefault)?.Insertion);
                sharedRows = int.TryParse(cells[1].GetAttribute("rowspan"), out var span) ? span : 1;
            }
            if (cells.Count is not (2 or 3) || shared is null || sharedRows-- <= 0)
                throw new FeePageException("eBay changed the layout of its fee table.");
            rules.Add(ReadRule(cells[0], cells[^1], shared));
        }
        return rules;
    }

    private static FeeRule ReadRule(IElement categoryCell, IElement feeCell, InsertionFee insertion)
    {
        var categories = new List<string>();
        var exceptions = new List<string>();
        var isDefault = false;
        var group = "";
        foreach (var (line, inList) in Lines(categoryCell))
        {
            if (line.StartsWith("Most categories", StringComparison.OrdinalIgnoreCase))
            {
                isDefault = true;
                continue;
            }
            if (SelectGroup().Match(line) is { Success: true } select)
            {
                group = select.Groups[1].Value + " > ";
                continue;
            }
            if (line.EndsWith(':'))
            {
                group = "";
                continue;
            }
            var name = line;
            if (Except().Match(line) is { Success: true } except)
            {
                name = except.Groups[1].Value;
                exceptions.AddRange(except.Groups[2].Value.Split(" and ").Select(e => $"{name} > {e.Trim()}"));
            }
            // names in a "Select ..." list belong to its group, paths outside the list stand alone
            categories.Add(inList ? group + name : name);
        }
        if (!isDefault && categories.Count == 0)
            throw new FeePageException("A row of the fee table has no category.");

        var portions = new List<FeePortion>();
        var brackets = new List<FeeBracket>();
        foreach (var (line, _) in Lines(feeCell))
            ReadFee(line, portions, brackets);
        CheckComplete(portions, brackets);
        return new FeeRule(isDefault, categories, exceptions, portions, brackets, insertion);
    }

    private static void ReadFee(string line, List<FeePortion> portions, List<FeeBracket> brackets)
    {
        if (FirstPortion().Match(line) is { Success: true } first)
        {
            portions.Add(new FeePortion(Percentage(first.Groups[1]), 0, Optional(first.Groups[2])));
        }
        else if (NextPortion().Match(line) is { Success: true } next)
        {
            portions.Add(new FeePortion(Percentage(next.Groups[1]), Number(next.Groups[2]), Optional(next.Groups[3])));
        }
        else if (Bracket().Match(line) is { Success: true } b)
        {
            var amount = Number(b.Groups[3]);
            var noOrderFee = b.Groups[5].Success;
            var words = (b.Groups[2].Value + b.Groups[4].Value).Trim().ToLowerInvariant();
            brackets.Add(words switch
            {
                "over" => new FeeBracket(Percentage(b.Groups[1]), amount, false, null, false, noOrderFee),
                "or more" => new FeeBracket(Percentage(b.Groups[1]), amount, true, null, false, noOrderFee),
                "less than" => new FeeBracket(Percentage(b.Groups[1]), null, false, amount, false, noOrderFee),
                "or less" => new FeeBracket(Percentage(b.Groups[1]), null, false, amount, true, noOrderFee),
                _ => throw new FeePageException($"Could not understand this fee: \"{line}\"")
            });
        }
        else
        {
            throw new FeePageException($"Could not understand this fee: \"{line}\"");
        }
    }

    /// <summary>The pieces must cover every price from zero up, with no gap and no overlap.</summary>
    private static void CheckComplete(List<FeePortion> portions, List<FeeBracket> brackets)
    {
        var ok = (portions.Count > 0) != (brackets.Count > 0);
        if (ok && portions.Count > 0)
        {
            ok = portions[0].Over == 0 && portions[^1].UpTo is null
                && portions.Zip(portions.Skip(1)).All(p => p.First.UpTo == p.Second.Over);
        }
        else if (ok)
        {
            ok = brackets.SelectMany(b => new[] { b.Min, b.Max }).OfType<decimal>()
                .SelectMany(edge => new[] { edge - 0.01m, edge, edge + 0.01m })
                .All(total => brackets.Count(b => b.Contains(total)) == 1);
        }
        if (!ok)
            throw new FeePageException("The fees for one category do not add up to a full price range.");
    }

    private static InsertionFee ReadInsertion(string text, InsertionFee? usualFee)
    {
        if (FreeThenPaid().Match(text) is { Success: true } usual)
            return new InsertionFee(Number(usual.Groups[2]), (int)Number(usual.Groups[1]), null);
        if (text.Equals("Free", StringComparison.OrdinalIgnoreCase))
            return new InsertionFee(0, 0, null);
        if (JustMoney().Match(text) is { Success: true } flat)
            return new InsertionFee(Number(flat.Groups[1]), 0, null);
        // athletic shoes: below that price the usual allowance and price apply
        if (usualFee is not null && FreeFrom().Match(text) is { Success: true } from)
            return usualFee with { FreeFromPrice = Number(from.Groups[1]) };
        throw new FeePageException($"Could not understand this listing fee: \"{text}\"");
    }

    /// <summary>The paragraphs and list items of a cell, in order.</summary>
    private static IEnumerable<(string Text, bool InList)> Lines(IElement cell)
    {
        var blocks = cell.QuerySelectorAll("p, li").Where(b => b.QuerySelector("p, li") is null).ToList();
        if (blocks.Count == 0)
            blocks = [cell];
        return blocks.Select(b => (Text: Clean(b.TextContent), InList: b.Closest("li") is not null))
            .Where(l => l.Text.Length > 0);
    }

    private static string Clean(string text) => Spaces().Replace(text, " ").Trim();

    private static Match Find(Regex regex, string text, string what) =>
        regex.Match(text) is { Success: true } match
            ? match
            : throw new FeePageException($"Could not find {what} on eBay's page.");

    private static decimal Number(Group group) =>
        decimal.Parse(group.Value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static decimal? Optional(Group group) => group.Success ? Number(group) : null;

    private static decimal Percentage(Group group)
    {
        var value = Number(group);
        return value is > 0 and < 40
            ? value
            : throw new FeePageException($"{value}% does not look like a real eBay fee.");
    }
}

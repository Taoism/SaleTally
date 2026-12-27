using System.Globalization;

namespace SaleTally.Core;

/// <summary>A percentage charged on the part of the sale between <see cref="Over"/> and <see cref="UpTo"/>.</summary>
public sealed record FeePortion(decimal Percent, decimal Over, decimal? UpTo);

/// <summary>A percentage charged on the whole sale when its total falls inside the bracket.</summary>
public sealed record FeeBracket(
    decimal Percent, decimal? Min, bool MinIncluded, decimal? Max, bool MaxIncluded, bool NoPerOrderFee)
{
    public bool Contains(decimal total) =>
        (Min is not { } min || total > min || (MinIncluded && total == min)) &&
        (Max is not { } max || total < max || (MaxIncluded && total == max));
}

/// <summary>What eBay charges to put up a listing.</summary>
/// <param name="Amount">Price of one listing.</param>
/// <param name="FreeListings">Free listings per month before the price applies.</param>
/// <param name="FreeFromPrice">Items at or above this price are listed for free.</param>
public sealed record InsertionFee(decimal Amount, int FreeListings, decimal? FreeFromPrice);

/// <summary>One row of eBay's fee table.</summary>
public sealed record FeeRule(
    bool IsDefault,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Exceptions,
    IReadOnlyList<FeePortion> Portions,
    IReadOnlyList<FeeBracket> Brackets,
    InsertionFee Insertion)
{
    /// <summary>Per-order fee of small orders when this category has its own.</summary>
    public decimal? SmallOrderFee { get; init; }

    public string Name => IsDefault ? "Most categories" : string.Join("; ", Categories);

    /// <summary>The rates in plain words; also used to notice changes.</summary>
    public string Describe()
    {
        var parts = Portions.Select(p =>
                p.UpTo is null && p.Over == 0 ? Percent(p.Percent)
                : p.UpTo is null ? $"{Percent(p.Percent)} over {Dollars(p.Over)}"
                : p.Over == 0 ? $"{Percent(p.Percent)} up to {Dollars(p.UpTo.Value)}"
                : $"{Percent(p.Percent)} from {Dollars(p.Over)} to {Dollars(p.UpTo.Value)}")
            .Concat(Brackets.Select(DescribeBracket));
        return string.Join(", ", parts);
    }

    private static string DescribeBracket(FeeBracket b)
    {
        var range = (b.Min, b.Max) switch
        {
            ({ } min, { } max) => $" from {Dollars(min)} to {Dollars(max)}",
            ({ } min, null) => b.MinIncluded ? $" for sales of {Dollars(min)} or more" : $" for sales over {Dollars(min)}",
            (null, { } max) => b.MaxIncluded ? $" for sales of {Dollars(max)} or less" : $" for sales under {Dollars(max)}",
            _ => ""
        };
        return Percent(b.Percent) + range + (b.NoPerOrderFee ? " (no per-order fee)" : "");
    }

    internal static string Percent(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "%";

    internal static string Dollars(decimal value) =>
        "$" + value.ToString(value == decimal.Truncate(value) ? "#,##0" : "#,##0.00", CultureInfo.InvariantCulture);
}

/// <summary>Everything read from eBay's selling fees page.</summary>
public sealed record FeeSchedule(
    DateTimeOffset CheckedAt,
    DateTimeOffset ChangedAt,
    decimal OrderThreshold,
    decimal SmallOrderFee,
    decimal LargeOrderFee,
    decimal InternationalPercent,
    decimal BelowStandardPercent,
    IReadOnlyList<FeeRule> Rules)
{
    /// <summary>Regulatory operating fee on the whole sale (not in the US).</summary>
    public decimal RegulatoryPercent { get; init; }
    /// <summary>VAT that eBay adds to the fees above, in percent.</summary>
    public decimal VatOnFees { get; init; }
    /// <summary>VAT that is already inside the fees above, in percent.</summary>
    public decimal VatInFees { get; init; }
    /// <summary>First match wins; empty where <see cref="InternationalPercent"/> covers everything.</summary>
    public IReadOnlyList<InternationalFee> International { get; init; } = [];
    public BuyerFee? BuyerFee { get; init; }

    /// <summary>Differences from an older schedule, in plain words. Empty when nothing changed.</summary>
    public IReadOnlyList<string> ChangesSince(FeeSchedule old)
    {
        var changes = new List<string>();
        var before = old.Rules.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var rule in Rules)
        {
            if (!before.Remove(rule.Name, out var was))
            {
                changes.Add($"{rule.Name}: new, {rule.Describe()}");
                continue;
            }
            if (was.Describe() != rule.Describe())
                changes.Add($"{rule.Name}: was {was.Describe()}, now {rule.Describe()}");
            if (was.Insertion != rule.Insertion)
                changes.Add($"{rule.Name}: the listing fee changed");
            if (!was.Exceptions.SequenceEqual(rule.Exceptions))
                changes.Add($"{rule.Name}: the exceptions changed");
        }
        changes.AddRange(before.Values.Select(r => $"{r.Name}: no longer listed separately"));

        Compare("Per-order fee (small orders)", old.SmallOrderFee, SmallOrderFee, FeeRule.Dollars);
        Compare("Per-order fee", old.LargeOrderFee, LargeOrderFee, FeeRule.Dollars);
        Compare("Small order limit", old.OrderThreshold, OrderThreshold, FeeRule.Dollars);
        Compare("International fee", old.InternationalPercent, InternationalPercent, FeeRule.Percent);
        Compare("Below Standard fee", old.BelowStandardPercent, BelowStandardPercent, FeeRule.Percent);
        return changes;

        void Compare(string name, decimal was, decimal now, Func<decimal, string> format)
        {
            if (was != now)
                changes.Add($"{name}: was {format(was)}, now {format(now)}");
        }
    }
}

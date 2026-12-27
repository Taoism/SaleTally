namespace SaleTally.Core;

public sealed record SaleInput
{
    public decimal Price { get; init; }
    public decimal ShippingCharged { get; init; }
    public decimal ShippingCost { get; init; }
    /// <summary>Sales tax or VAT of the buyer, in percent.</summary>
    public decimal TaxPercent { get; init; }
    public TaxMode TaxMode { get; init; } = TaxMode.Added;
    /// <summary>The tax is a percentage of the price that contains it (Brazil).</summary>
    public bool TaxIsPartOfPrice { get; init; }
    /// <summary>The seller hands the VAT inside the price to the tax office, and gets the VAT on eBay's fees back.</summary>
    public bool VatRegistered { get; init; }
    /// <summary>Promoted Listings ad rate, in percent.</summary>
    public decimal AdPercent { get; init; }
    public bool FreeListingsUsedUp { get; init; }
    /// <summary>eBay's extra fee for a buyer abroad, in percent.</summary>
    public decimal InternationalPercent { get; init; }
    public bool BelowStandard { get; init; }
    /// <summary>Used instead of the category's percentage when someone sees a different one at eBay.</summary>
    public decimal? OwnFeePercent { get; init; }
}

public sealed record SaleResult(
    decimal Tax,
    decimal BuyerFee,
    decimal BuyerPays,
    decimal FinalValueFee,
    decimal PerOrderFee,
    decimal RegulatoryFee,
    decimal InsertionFee,
    decimal InternationalFee,
    decimal BelowStandardFee,
    decimal AdFee,
    decimal VatOnFees,
    decimal TaxOwed,
    decimal ShippingCost,
    decimal Received)
{
    public decimal TotalFees =>
        FinalValueFee + PerOrderFee + RegulatoryFee + InsertionFee + InternationalFee + BelowStandardFee + AdFee + VatOnFees;

    /// <summary>What is left after eBay's fees, postage and the seller's own VAT.</summary>
    public decimal YouKeep => Received - TotalFees - ShippingCost - TaxOwed;
}

public static class Calculator
{
    public static SaleResult Calculate(SaleInput sale, FeeRule rule, FeeSchedule fees)
    {
        var received = sale.Price + sale.ShippingCharged;
        var tax = Cents(received * sale.TaxPercent / (sale.TaxMode == TaxMode.Included && !sale.TaxIsPartOfPrice ? 100 + sale.TaxPercent : 100));
        // eBay charges its percentage on everything the buyer pays through eBay, tax included
        var total = received + (sale.TaxMode == TaxMode.Added ? tax : 0);

        var bracket = sale.OwnFeePercent is null ? rule.Brackets.FirstOrDefault(b => b.Contains(total)) : null;
        var finalValue = (sale.OwnFeePercent, bracket) switch
        {
            ({ } own, _) => total * own / 100,
            (_, not null) => total * bracket.Percent / 100,
            _ => rule.Portions.Sum(p => PortionOf(total, p) * p.Percent / 100)
        };

        var perOrder = 0m;
        if (total > 0 && bracket is not { NoPerOrderFee: true })
            perOrder = total <= fees.OrderThreshold ? rule.SmallOrderFee ?? fees.SmallOrderFee : fees.LargeOrderFee;

        var buyerFee = Cents(fees.BuyerFee?.On(sale.Price) ?? 0);
        var result = new SaleResult(
            Tax: tax,
            BuyerFee: buyerFee,
            BuyerPays: total + buyerFee,
            FinalValueFee: Cents(finalValue),
            PerOrderFee: perOrder,
            RegulatoryFee: Cents(total * fees.RegulatoryPercent / 100),
            InsertionFee: Insertion(sale, rule.Insertion),
            InternationalFee: Cents(total * sale.InternationalPercent / 100),
            BelowStandardFee: sale.BelowStandard ? Cents(total * fees.BelowStandardPercent / 100) : 0,
            AdFee: Cents(total * sale.AdPercent / 100),
            VatOnFees: 0,
            TaxOwed: sale.VatRegistered && sale.TaxMode == TaxMode.Included ? tax : 0,
            ShippingCost: sale.ShippingCost,
            Received: received);
        return result with { VatOnFees = FeeVat(result.TotalFees, fees, sale.VatRegistered) };
    }

    /// <summary>VAT on top of eBay's fees; negative when a registered seller gets back the VAT inside them.</summary>
    private static decimal FeeVat(decimal feeTotal, FeeSchedule fees, bool registered) => registered
        ? -Cents(feeTotal * fees.VatInFees / (100 + fees.VatInFees))
        : Cents(feeTotal * fees.VatOnFees / 100);

    internal static decimal PortionOf(decimal total, FeePortion portion) =>
        Math.Max(0, Math.Min(total, portion.UpTo ?? total) - portion.Over);

    private static decimal Insertion(SaleInput sale, InsertionFee fee)
    {
        if (fee.FreeFromPrice is { } free && sale.Price >= free)
            return 0;
        return fee.FreeListings > 0 && !sale.FreeListingsUsedUp ? 0 : fee.Amount;
    }

    private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

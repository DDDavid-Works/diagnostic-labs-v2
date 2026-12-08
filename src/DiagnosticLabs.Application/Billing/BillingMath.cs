namespace DiagnosticLabs.Application.Billing;

/// <summary>One step of a discount: a fixed amount or a percentage (exactly one of them is set).</summary>
public sealed record DiscountStep(decimal? Amount, decimal? Percentage);

/// <summary>What one step took off, and what is left after it.</summary>
public sealed record DiscountStepResult(DiscountStep Step, decimal Cut, decimal Remaining);

/// <summary>The money rules shared by registration and payment, kept in one place so both agree.</summary>
public static class BillingMath
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The discount in money. A percentage (of the price) wins over a fixed amount, and a discount never exceeds the price,
    /// so the amount due can not go negative.
    /// </summary>
    public static decimal DiscountTotal(decimal price, decimal? amount, decimal? percentage)
    {
        var total = percentage is { } p ? Round(price * p / 100m) : amount ?? 0m;
        return Math.Clamp(total, 0m, Math.Max(price, 0m));
    }

    /// <summary>
    /// A discount made of several steps, applied one after another in the order given: each step is taken off what is left after the
    /// one before (a percentage is a percentage of what is left). No step takes more than what is left, so the amount due never goes below zero.
    /// </summary>
    public static IReadOnlyList<DiscountStepResult> ApplySteps(decimal price, IEnumerable<DiscountStep> steps)
    {
        var remaining = Math.Max(price, 0m);
        var results = new List<DiscountStepResult>();
        foreach (var step in steps)
        {
            var cut = step.Percentage is { } p ? Round(remaining * p / 100m) : step.Amount ?? 0m;
            cut = Math.Clamp(cut, 0m, remaining);
            remaining -= cut;
            results.Add(new DiscountStepResult(step, cut, remaining));
        }

        return results;
    }

    /// <summary>The total discount of a discount made of steps (see <see cref="ApplySteps"/>).</summary>
    public static decimal DiscountTotal(decimal price, IEnumerable<DiscountStep> steps) =>
        ApplySteps(price, steps).Sum(r => r.Cut);

    /// <summary>
    /// Splits <paramref name="total"/> over lines in proportion to their prices (rounded to cents; the last line takes what rounding leaves, so the
    /// shares always add up to the total). Lines that are all free share it equally. This is what each test of a registration is worth after its
    /// discount, which is what a refund of that test gives back at most.
    /// </summary>
    public static IReadOnlyList<decimal> Shares(decimal total, IReadOnlyList<decimal> prices)
    {
        if (prices.Count == 0)
            return [];

        total = Math.Max(total, 0m);
        var weight = prices.Sum(p => Math.Max(p, 0m));
        var shares = new decimal[prices.Count];
        var given = 0m;
        for (var i = 0; i < prices.Count - 1; i++)
        {
            shares[i] = Round(weight == 0m ? total / prices.Count : total * Math.Max(prices[i], 0m) / weight);
            given += shares[i];
        }

        shares[^1] = Math.Max(total - given, 0m);
        return shares;
    }

    /// <summary>The discount of a registration as it stands: its maintained discount's steps when it has them, otherwise its typed discount.</summary>
    public static decimal DiscountOf(decimal price, IReadOnlyCollection<DiscountStep> steps, decimal? amount, decimal? percentage) =>
        steps.Count > 0 ? DiscountTotal(price, steps) : DiscountTotal(price, amount, percentage);
}

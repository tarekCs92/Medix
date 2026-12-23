using Medix.SharedKernel;

namespace Medix.Modules.Customers.Domain;

/// <summary>
/// Append-only loyalty points of a customer in one branch (customers.loyalty_ledger). Balance = SUM(points).
/// Points are kept per branch because an offline branch cannot see what another branch redeemed. Sync class: ledger.
/// </summary>
public sealed class LoyaltyEntry : LedgerEntity
{
    public Guid CustomerId { get; set; }
    public required string EntryType { get; set; }

    /// <summary>Positive adds points, negative takes them.</summary>
    public int Points { get; set; }

    /// <summary>Money behind the entry: the discount of a redemption, the sale or refund otherwise.</summary>
    public decimal Amount { get; set; }
    public required string DocType { get; set; }
    public Guid DocId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Note { get; set; }
}

public static class LoyaltyEntryTypes
{
    public const string Earn = "earn";
    public const string Redeem = "redeem";
    public const string ReturnReverse = "return_reverse";
    public const string RedeemRefund = "redeem_refund";
    public const string Adjust = "adjust";

    public static readonly string[] All = [Earn, Redeem, ReturnReverse, RedeemRefund, Adjust];
}

/// <summary>Pure rules for earning, redeeming, and giving back points.</summary>
public static class LoyaltyRules
{
    public static int Earned(decimal amount, decimal earnPer) =>
        earnPer <= 0m || amount <= 0m ? 0 : (int)Math.Min(int.MaxValue, decimal.Floor(amount / earnPer));

    public static decimal ValueOf(int points, decimal pointValue) =>
        decimal.Round(points * pointValue, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Points that go back with one return, when <paramref name="fractionBefore"/> of the goods was already returned and
    /// <paramref name="fractionAfter"/> is returned now. Partial returns add up to exactly all the points.
    /// </summary>
    public static int ReturnShare(int points, decimal fractionBefore, decimal fractionAfter)
    {
        int UpTo(decimal fraction) => (int)decimal.Floor(points * Math.Clamp(fraction, 0m, 1m));
        return UpTo(fractionAfter) - UpTo(fractionBefore);
    }
}

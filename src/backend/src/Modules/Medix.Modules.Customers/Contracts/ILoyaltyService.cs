using Medix.SharedKernel;

namespace Medix.Modules.Customers.Contracts;

public sealed record LoyaltySaleCommand(
    Guid BranchId,
    Guid CustomerId,
    Guid InvoiceId,
    string InvoiceNumber,
    DateTimeOffset OccurredAt,
    int EarnedPoints,
    decimal EarnedOn,
    int RedeemedPoints,
    decimal RedeemedValue);

public sealed record LoyaltyReturnCommand(
    Guid BranchId,
    Guid CustomerId,
    Guid ReturnId,
    string ReturnNumber,
    DateTimeOffset OccurredAt,
    int EarnedPointsBack,
    int RedeemedPointsBack,
    decimal RefundTotal);

/// <summary>Loyalty points of a customer in one branch. The record methods run inside the caller's shared SQL transaction.</summary>
public interface ILoyaltyService
{
    Task<IReadOnlyDictionary<Guid, int>> GetBalancesAsync(
        Guid branchId, IReadOnlyCollection<Guid> customerIds, CancellationToken cancellationToken);

    /// <summary>Refuses a redemption larger than the balance; two sales of one customer wait for each other.</summary>
    Task<Result> RecordSaleAsync(LoyaltySaleCommand command, CancellationToken cancellationToken);

    /// <summary>Takes back what the returned goods earned and gives back what was redeemed on them.</summary>
    Task RecordReturnAsync(LoyaltyReturnCommand command, CancellationToken cancellationToken);
}

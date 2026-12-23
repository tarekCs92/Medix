using Medix.SharedKernel;

namespace Medix.Modules.Customers.Contracts;

public sealed record CustomerCreditSummary(
    Guid Id,
    string Code,
    string Name,
    string? Phone,
    bool AllowCredit,
    decimal? CreditLimit,
    decimal CurrentBalance,
    bool IsActive,
    string? Address = null);

public sealed record ChargeCustomerCreditCommand(
    Guid BranchId,
    Guid CustomerId,
    decimal Amount,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

public sealed record CreditCustomerReturnCommand(
    Guid BranchId,
    Guid CustomerId,
    decimal Amount,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

/// <summary>Public contract for querying customers and posting credit ledger rows inside the caller's shared SQL TX.</summary>
public interface ICustomerCreditService
{
    Task<Result<CustomerCreditSummary>> ChargeSaleCreditAsync(
        ChargeCustomerCreditCommand command,
        CancellationToken cancellationToken);

    Task<Result> CreditSaleReturnAsync(
        CreditCustomerReturnCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CustomerCreditSummary>> QuickSearchAsync(
        string? query,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Customers by id with their live balance (positive = the customer owes the pharmacy).</summary>
    Task<IReadOnlyDictionary<Guid, CustomerCreditSummary>> GetByIdsAsync(
        IReadOnlyCollection<Guid> customerIds,
        CancellationToken cancellationToken);
}

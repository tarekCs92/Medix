namespace Medix.Modules.Customers.Contracts;

public sealed record DispensedItem(Guid ProductId, int QtyBase);

/// <summary>Regular medicines of customers. A sale to the customer moves the next due date by itself.</summary>
public interface IRefillService
{
    /// <summary>Runs inside the sale's shared SQL transaction.</summary>
    Task MarkDispensedAsync(
        Guid branchId, Guid customerId, IReadOnlyList<DispensedItem> items, DateTimeOffset occurredAt, CancellationToken cancellationToken);

    /// <summary>Customers of the branch with a medicine due by the date.</summary>
    Task<int> CountDueCustomersAsync(Guid branchId, DateOnly dueBy, CancellationToken cancellationToken);

    /// <summary>How many medicines each of these customers has due by the date.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountDueAsync(
        Guid branchId, IReadOnlyCollection<Guid> customerIds, DateOnly dueBy, CancellationToken cancellationToken);
}

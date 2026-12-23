namespace Medix.Modules.Inventory.Contracts;

public interface IProductLocations
{
    /// <summary>Shelf of each product that has one in the branch.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetShelvesAsync(
        Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);
}

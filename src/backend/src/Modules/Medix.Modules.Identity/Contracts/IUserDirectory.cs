namespace Medix.Modules.Identity.Contracts;

/// <summary>Public read contract for resolving tenant users' display names without exposing IdentityDbContext.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, string>> GetUserFullNamesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken);
}

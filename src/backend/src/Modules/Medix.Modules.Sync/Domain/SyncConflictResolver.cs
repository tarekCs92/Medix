namespace Medix.Modules.Sync.Domain;

public enum LwwOutcome
{
    IncomingWins,
    ExistingWins,
}

/// <summary>Deterministic Last-Writer-Wins comparator for shared-class sync rows.</summary>
public static class SyncConflictResolver
{
    public static LwwOutcome ResolveLww(
        DateTimeOffset incomingUpdatedAt,
        Guid? incomingNodeId,
        DateTimeOffset existingUpdatedAt,
        Guid? existingNodeId)
    {
        if (incomingUpdatedAt > existingUpdatedAt)
        {
            return LwwOutcome.IncomingWins;
        }

        if (incomingUpdatedAt < existingUpdatedAt)
        {
            return LwwOutcome.ExistingWins;
        }

        // Tie-break deterministically: higher node ID wins (cloud = Guid.Empty).
        Guid incomingKey = incomingNodeId ?? Guid.Empty;
        Guid existingKey = existingNodeId ?? Guid.Empty;
        return incomingKey.CompareTo(existingKey) >= 0
            ? LwwOutcome.IncomingWins
            : LwwOutcome.ExistingWins;
    }
}

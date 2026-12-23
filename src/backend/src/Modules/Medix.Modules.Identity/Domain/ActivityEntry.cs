using Medix.SharedKernel;

namespace Medix.Modules.Identity.Domain;

/// <summary>
/// Append-only record of a sensitive action (identity.activity_log): who did it, for how much, on which document,
/// and which manager approved it. Sync class: ledger.
/// </summary>
public sealed class ActivityEntry : LedgerEntity
{
    public required string Action { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? UserId { get; set; }

    /// <summary>The manager whose PIN allowed the action; null when the user needed no approval.</summary>
    public Guid? ApprovedBy { get; set; }
    public decimal? Amount { get; set; }
    public string? DocType { get; set; }
    public Guid? DocId { get; set; }
    public string? DocNumber { get; set; }
    public string? Details { get; set; }
}

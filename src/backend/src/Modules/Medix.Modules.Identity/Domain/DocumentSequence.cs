namespace Medix.Modules.Identity.Domain;

/// <summary>Per-branch, per-document-type, per-year sequence (identity.document_sequences, local).</summary>
public sealed class DocumentSequence
{
    public Guid BranchId { get; set; }
    public required string DocType { get; set; }
    public int Year { get; set; }
    public int NextValue { get; set; }
}

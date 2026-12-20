namespace Medix.SharedKernel;

/// <summary>Every persisted entity. Id is assigned in the app (<see cref="NewId"/>).</summary>
public abstract class Entity
{
    // Assigned at construction so several new rows can be tracked before SaveChanges.
    public Guid Id { get; set; } = NewId.Next();
}

public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }
    Guid? CreatedBy { get; set; }
    DateTimeOffset UpdatedAt { get; set; }
    Guid? UpdatedBy { get; set; }
}

public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public interface ISoftDelete
{
    bool IsDeleted { get; set; }
}

public interface ISyncable
{
    /// <summary>Node that created the row; null = cloud.</summary>
    Guid? OriginNodeId { get; set; }

    /// <summary>SQL Server rowversion: concurrency token and cloud pull cursor.</summary>
    byte[] RowVersion { get; set; }
}

/// <summary>The BASE column set from docs/database/README.md.</summary>
public abstract class TenantEntity : Entity, ITenantOwned, IAuditable, ISoftDelete, ISyncable
{
    public Guid TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>BRANCH = BASE + branch_id.</summary>
public abstract class BranchEntity : TenantEntity
{
    public Guid BranchId { get; set; }
}

/// <summary>LEDGER = append-only row (no updated_*, no is_deleted).</summary>
public abstract class LedgerEntity : Entity, ITenantOwned, ISyncable
{
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>LINE = child row of a document, synced inside its parent message.</summary>
public abstract class DocumentLineEntity : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public int LineNo { get; set; }
}

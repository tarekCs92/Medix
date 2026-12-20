using Medix.SharedKernel;

namespace Medix.Modules.Catalog.Domain;

/// <summary>Tenant product category (catalog.categories). Sync class: shared.</summary>
public sealed class Category : TenantEntity
{
    public required string NameAr { get; set; }
    public string? NameEn { get; set; }
    public Guid? ParentId { get; set; }
    public int Sort { get; set; }
}

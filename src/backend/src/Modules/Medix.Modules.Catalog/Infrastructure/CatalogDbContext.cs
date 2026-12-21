using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Catalog.Infrastructure;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "catalog";

    public override string Schema => SchemaName;

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");

        builder.Property(c => c.NameAr).HasMaxLength(200);
        builder.Property(c => c.NameEn).HasMaxLength(200);
        builder.HasIndex(c => new { c.TenantId, c.Sort });

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(c => c.ParentId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products", t => t.HasCheckConstraint(
            "ck_products_product_type",
            $"product_type IN ({string.Join(", ", ProductTypes.All.Select(s => $"'{s}'"))})"));

        builder.Property(p => p.Code).HasMaxLength(64);
        builder.Property(p => p.NameAr).HasMaxLength(200);
        builder.Property(p => p.NameEn).HasMaxLength(200);
        builder.Property(p => p.GenericName).HasMaxLength(300);
        builder.Property(p => p.TherapeuticClass).HasMaxLength(120);
        builder.Property(p => p.Manufacturer).HasMaxLength(200);
        builder.Property(p => p.ProductType).HasMaxLength(16);
        builder.Property(p => p.TaxRate).HasPrecision(5, 2);
        builder.Property(p => p.AlternativeSearchCount).HasDefaultValue(0);
        builder.Property(p => p.SearchText).HasMaxLength(Product.SearchTextMaxLength);

        builder.HasIndex(p => new { p.TenantId, p.Code })
            .IsUnique()
            .HasFilter("is_deleted = 0");

        builder.HasIndex(p => new { p.TenantId, p.SearchText });
        builder.HasIndex(p => new { p.TenantId, p.TherapeuticClass });
        builder.HasIndex(p => new { p.TenantId, p.AlternativeSearchCount, p.LastAlternativeSearchedAt });

        builder.HasIndex(p => new { p.TenantId, p.MasterDrugId })
            .IsUnique()
            .HasFilter("is_deleted = 0 AND master_drug_id IS NOT NULL");

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(p => p.Units)
            .WithOne()
            .HasForeignKey(u => u.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(p => p.Barcodes)
            .WithOne()
            .HasForeignKey(b => b.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    public void Configure(EntityTypeBuilder<ProductUnit> builder)
    {
        builder.ToTable("product_units", t => t.HasCheckConstraint(
            "ck_product_units_factor",
            "factor >= 1"));

        builder.Property(u => u.Name).HasMaxLength(64);

        builder.HasIndex(u => new { u.ProductId, u.Factor })
            .IsUnique()
            .HasFilter("is_deleted = 0");
    }
}

internal sealed class ProductBarcodeConfiguration : IEntityTypeConfiguration<ProductBarcode>
{
    public void Configure(EntityTypeBuilder<ProductBarcode> builder)
    {
        builder.ToTable("product_barcodes");

        builder.Property(b => b.Barcode).HasMaxLength(64);

        builder.HasIndex(b => new { b.TenantId, b.Barcode })
            .IsUnique()
            .HasFilter("is_deleted = 0");

        builder.HasOne<ProductUnit>()
            .WithMany()
            .HasForeignKey(b => b.UnitId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

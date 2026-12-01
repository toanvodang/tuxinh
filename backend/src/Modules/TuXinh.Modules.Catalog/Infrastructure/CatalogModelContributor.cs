using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Catalog.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Catalog.Infrastructure;

internal sealed class CatalogModelContributor : IModelContributor
{
    private const string Schema = "catalog";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Category>(b =>
        {
            b.ToTable("categories", Schema);
            b.HasKey(x => x.Id);
            b.Ignore(x => x.DomainEvents);
            b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.Slug).HasMaxLength(100);
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasIndex(x => x.ParentId);
            b.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AttributeDefinition>(b =>
        {
            b.ToTable("attribute_definitions", Schema);
            b.HasKey(x => x.Id);
            b.Ignore(x => x.DomainEvents);
            b.Property(x => x.Code).HasMaxLength(50);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.Unit).HasMaxLength(20);
            b.Property(x => x.Group).HasMaxLength(50);
            b.Property(x => x.DataType).HasConversion<string>().HasMaxLength(20);
            b.OwnsMany(x => x.Options, o => o.ToJson());
        });

        modelBuilder.Entity<CategoryAttribute>(b =>
        {
            b.ToTable("category_attributes", Schema);
            b.HasKey(x => new { x.CategoryId, x.AttributeId });
            b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<AttributeDefinition>().WithMany().HasForeignKey(x => x.AttributeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Province>(b =>
        {
            b.ToTable("provinces", Schema);
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(50);
            b.Property(x => x.OfficialCode).HasMaxLength(10);
            b.HasIndex(x => x.OfficialCode).IsUnique();
            b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.ShortName).HasMaxLength(50);
            b.Property(x => x.Center).HasColumnType("geography (point, 4326)");
            b.Property(x => x.Slug).HasMaxLength(100);
            b.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<Ward>(b =>
        {
            b.ToTable("wards", Schema);
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(80);
            b.Property(x => x.OfficialCode).HasMaxLength(10);
            b.HasIndex(x => x.OfficialCode).IsUnique();
            b.Property(x => x.ProvinceCode).HasMaxLength(50);
            b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.Slug).HasMaxLength(100);
            b.Property(x => x.Center).HasColumnType("geography (point, 4326)");
            b.Property(x => x.ManualOverride).HasDefaultValue(false);
            b.HasIndex(x => new { x.ProvinceCode, x.Slug }).IsUnique();

            b.HasOne<Province>().WithMany().HasForeignKey(x => x.ProvinceCode).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

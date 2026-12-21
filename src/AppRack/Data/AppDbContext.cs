using AppRack.Apps;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AppRack.Data;

/// <summary>
/// The only database context. <see cref="AppData"/> holds the documents of all mini apps, <see cref="Users"/> the
/// people who can sign in. The schema is final; the existing migrations create it at startup.
/// Every document written through <c>SaveChanges</c> must match the JSON schema of its type.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppDataItem> AppData => Set<AppDataItem>();

    public DbSet<User> Users => Set<User>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateAppData();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateAppData();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // New and rewritten documents only: a soft delete leaves the value as it is, even when it predates the schema.
    private void ValidateAppData()
    {
        foreach (var entry in ChangeTracker.Entries<AppDataItem>())
        {
            if (entry.State != EntityState.Added && !(entry.State == EntityState.Modified && entry.Property(item => item.Value).IsModified))
            {
                continue;
            }

            var item = entry.Entity;
            var address = $"{item.App}/{item.Type}/{item.Key}";
            var type = AppDataTypes.Find(item.App, item.Type)
                ?? throw new InvalidAppDataException(address, ["the type is not registered in Apps/Schemas/types.json"]);
            var errors = type.Validate(item.Value);
            if (errors.Count > 0)
            {
                throw new InvalidAppDataException(address, errors);
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppDataItem>(entity =>
        {
            entity.ToTable("AppData", table =>
            {
                table.HasCheckConstraint("CK_AppData_Value_IsJson", "json_valid(Value)");
                table.HasCheckConstraint("CK_AppData_Revision", "Revision >= 1");
            });
            entity.Property(item => item.App).HasMaxLength(100);
            entity.Property(item => item.Type).HasMaxLength(100);
            entity.Property(item => item.Key).HasMaxLength(200);
            // Optimistic locking: an UPDATE only succeeds when the row still has the revision we read.
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => new { item.App, item.Type, item.Key }).IsUnique();
            entity.HasIndex(item => new { item.App, item.Type, item.Date });
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.Property(user => user.Username).HasMaxLength(50);
            entity.HasIndex(user => user.Username).IsUnique();
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite stores times as text without a time zone. Everything App Rack writes is UTC, so mark it as UTC on read.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value.ToUniversalTime(),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

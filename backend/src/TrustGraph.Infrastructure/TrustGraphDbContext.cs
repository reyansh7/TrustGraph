using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TrustGraph.Infrastructure;

public sealed class TrustGraphDbContext(DbContextOptions<TrustGraphDbContext> options)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<PlatformState> PlatformStates => Set<PlatformState>();

    public DbSet<StreamHead> StreamHeads => Set<StreamHead>();

    public DbSet<Entity> Entities => Set<Entity>();

    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<PlatformState>(table =>
        {
            table.ToTable("platform_state");
            table.HasKey(row => row.Singleton);
            table.Property(row => row.Singleton).HasColumnName("singleton").ValueGeneratedNever();
            table.Property(row => row.Epoch).HasColumnName("epoch");
        });

        modelBuilder.Entity<StreamHead>(table =>
        {
            table.ToTable("stream_heads");
            table.HasKey(row => row.StreamId);
            table.Property(row => row.StreamId).HasColumnName("stream_id");
            table.Property(row => row.Version).HasColumnName("version");
        });

        modelBuilder.Entity<Entity>(table =>
        {
            table.ToTable("entities");
            table.HasKey(row => row.Id);
            table.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            table.Property(row => row.Kind).HasColumnName("kind");
            table.Property(row => row.DisplayName).HasColumnName("display_name");
            table.Property(row => row.IngestedBy).HasColumnName("ingested_by");
            table.Property(row => row.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("clock_timestamp()");
        });

        modelBuilder.Entity<IdempotencyKey>(table =>
        {
            table.ToTable("idempotency_keys");
            table.HasKey(row => new { row.ClientId, row.Key });
            table.Property(row => row.ClientId).HasColumnName("client_id");
            table.Property(row => row.Key).HasColumnName("key");
            table.Property(row => row.RequestHash).HasColumnName("request_hash");
            table.Property(row => row.ResponseStatus).HasColumnName("response_status");
            table.Property(row => row.ResponseBody).HasColumnName("response_body");
            table.Property(row => row.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("clock_timestamp()");
        });

        modelBuilder.Entity<Session>(table =>
        {
            table.ToTable("sessions");
            table.HasKey(row => row.Id);
            table.Property(row => row.Id).HasColumnName("id");
            table.Property(row => row.Subject).HasColumnName("subject");
            table.Property(row => row.Issuer).HasColumnName("issuer");
            table.Property(row => row.Ticket).HasColumnName("ticket");
            table.Property(row => row.CreatedAt).HasColumnName("created_at");
            table.Property(row => row.LastSeenAt).HasColumnName("last_seen_at");
            table.Property(row => row.ExpiresAt).HasColumnName("expires_at");
            table.HasIndex(row => row.ExpiresAt).HasDatabaseName("sessions_expires_at");
        });

        modelBuilder.Entity<DataProtectionKey>(table =>
        {
            table.ToTable("data_protection_keys");
            table.Property(row => row.Id).HasColumnName("id");
            table.Property(row => row.FriendlyName).HasColumnName("friendly_name");
            table.Property(row => row.Xml).HasColumnName("xml");
        });
    }
}

// For `dotnet ef` only, which needs a context without a running application. It never connects.
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<TrustGraphDbContext>
{
    public TrustGraphDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TrustGraphDbContext>().UseNpgsql("Host=design-time-only").Options);
}

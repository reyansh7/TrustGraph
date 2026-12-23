namespace TrustGraph.Infrastructure;

// The rows Phase 1 reads or writes. contracts/sql/001_core.sql defines the others; they are mapped when used.
// Column types, constraints and grants live in the migrations, not here.

/// <summary>One row: the epoch, raised after a restore.</summary>
public sealed class PlatformState
{
    public bool Singleton { get; set; }

    public int Epoch { get; set; }
}

public sealed class StreamHead
{
    public required string StreamId { get; set; }

    public long Version { get; set; }
}

public sealed class Entity
{
    public Guid Id { get; set; }

    public required string Kind { get; set; }

    public required string DisplayName { get; set; }

    public required string IngestedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class IdempotencyKey
{
    /// <summary>The authenticated principal (ADR 0035, decision 3).</summary>
    public required string ClientId { get; set; }

    public required string Key { get; set; }

    public required byte[] RequestHash { get; set; }

    public int ResponseStatus { get; set; }

    public required byte[] ResponseBody { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A browser session (ADR 0011). The cookie holds a random key; only its hash is stored.</summary>
public sealed class Session
{
    public required byte[] Id { get; set; }

    public required string Subject { get; set; }

    public required string Issuer { get; set; }

    /// <summary>The authentication ticket, encrypted with Data Protection.</summary>
    public required byte[] Ticket { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>The absolute limit: no activity extends it.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}

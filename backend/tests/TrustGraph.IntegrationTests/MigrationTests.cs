using System.Numerics;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TrustGraph.Infrastructure;

namespace TrustGraph.IntegrationTests;

public sealed class MigrationTests(PostgresFixture postgres)
{
    private const string ApiPassword = "test-only-api";
    private const string GraphPassword = "test-only-graph";
    private static readonly ServicePasswords Passwords = new(ApiPassword, GraphPassword);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_fresh_database_gets_the_reference_schema_and_the_Phase_1_tables()
    {
        var database = await postgres.CreateDatabaseAsync();

        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        var tables = await database.QueryAsync(
            "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY tablename COLLATE \"C\"");
        Assert.Subset(
            tables.ToHashSet(),
            new HashSet<string> { "entities", "transfers", "domain_events", "idempotency_keys", "sessions", "data_protection_keys" });
        Assert.Equal(["1"], await database.QueryAsync("SELECT epoch FROM platform_state"));
        Assert.Equal(["chain:1", "ledger", "reference"], await database.QueryAsync(
            "SELECT stream_id FROM stream_heads ORDER BY stream_id COLLATE \"C\""));
        Assert.Equal(["2"], await database.QueryAsync("SELECT count(*) FROM \"__EFMigrationsHistory\""));
    }

    [Fact]
    public async Task Migrating_again_changes_nothing()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        Assert.Equal(["2"], await database.QueryAsync("SELECT count(*) FROM \"__EFMigrationsHistory\""));
        Assert.Equal(["3"], await database.QueryAsync("SELECT count(*) FROM stream_heads"));
    }

    [Fact]
    public async Task A_database_at_the_first_migration_is_upgraded_and_keeps_its_rows()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using (var context = database.Context(database.Migrator))
        {
            var first = context.Database.GetMigrations().First();
            await context.GetService<IMigrator>().MigrateAsync(first, Cancel);
        }

        await PostgresFixture.ExecuteAsync(database.Superuser, """
            INSERT INTO entities (id, kind, display_name, ingested_by)
            VALUES ('0192f0c1-7a10-7000-8000-000000000001', 'person', 'Kept', 'upgrade-test');
            INSERT INTO idempotency_keys (client_id, key, request_hash, response_status, response_body)
            VALUES ('c', 'k', decode(repeat('ab', 32), 'hex'), 201, '\x7b7d')
            """);
        Assert.Empty(await database.QueryAsync("SELECT tablename FROM pg_tables WHERE tablename = 'sessions'"));

        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        Assert.Equal(["Kept"], await database.QueryAsync("SELECT display_name FROM entities"));
        Assert.Equal(["1"], await database.QueryAsync("SELECT count(*) FROM idempotency_keys"));
        Assert.Equal(["sessions"], await database.QueryAsync("SELECT tablename FROM pg_tables WHERE tablename = 'sessions'"));
    }

    [Fact]
    public async Task The_model_has_no_change_that_lacks_a_migration()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var context = database.Context(database.Migrator);

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Only_the_service_logins_may_connect()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);
        var outsider = $"tg_test_outsider_{Guid.NewGuid():N}";
        await PostgresFixture.ExecuteAsync(database.Superuser, $"CREATE ROLE {outsider} LOGIN PASSWORD 'test-only-outsider'");
        try
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() =>
                PostgresFixture.ExecuteAsync(database.As(outsider, "test-only-outsider"), "SELECT 1"));

            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
            await PostgresFixture.ExecuteAsync(database.As("tg_api_login", ApiPassword), "SELECT 1");
            await PostgresFixture.ExecuteAsync(database.As("tg_graph_login", GraphPassword), "SELECT 1");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await PostgresFixture.ExecuteAsync(database.Superuser, $"DROP ROLE {outsider}");
        }
    }

    // PostgreSQL only warns when a role that does not own a database tries to close it, so this is checked.
    [Fact]
    public async Task A_migrator_that_cannot_close_the_database_is_told()
    {
        var database = await postgres.CreateDatabaseAsync();
        var name = new NpgsqlConnectionStringBuilder(database.Migrator).Database;
        var migrator = new NpgsqlConnectionStringBuilder(database.Migrator).Username;
        await PostgresFixture.ExecuteAsync(database.Superuser, $"""
            ALTER DATABASE {name} OWNER TO CURRENT_USER;
            GRANT ALL ON DATABASE {name} TO {migrator};
            GRANT ALL ON SCHEMA public TO {migrator};
            """);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel));

        Assert.Contains("must own the database", error.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_first_migration_runs_the_reference_schema_unchanged()
    {
        using var stream = typeof(TrustGraphDbContext).Assembly.GetManifestResourceStream("001_core.sql")!;

        // contracts/sql/001_core.sql is frozen once a migration has run it. Change the schema with a migration.
        Assert.Equal(
            "a4737774a2488d2746e6d149b8aff3b01b1b596b368fc07614922d582ae9b374",
            Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    [Fact]
    public async Task Every_mapped_table_can_be_written_and_read_by_the_API_role()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);
        var api = database.As("tg_api_login", ApiPassword);
        var now = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        var entityId = Guid.CreateVersion7();
        var sessionId = SHA256.HashData([1, 2, 3]);

        await using (var context = database.Context(api))
        {
            context.Entities.Add(new Entity { Id = entityId, Kind = "person", DisplayName = "Ada", IngestedBy = "test" });
            context.IdempotencyKeys.Add(new IdempotencyKey
            {
                ClientId = "client", Key = "key", RequestHash = new byte[32], ResponseStatus = 201, ResponseBody = [123, 125],
            });
            context.Sessions.Add(new Session
            {
                Id = sessionId, Subject = "s", Issuer = "i", Ticket = [9], CreatedAt = now, LastSeenAt = now,
                ExpiresAt = now.AddHours(8),
            });
            context.DataProtectionKeys.Add(new DataProtectionKey { FriendlyName = "key-1", Xml = "<key/>" });
            await context.SaveChangesAsync(Cancel);
        }

        await using (var context = database.Context(api))
        {
            var entity = await context.Entities.SingleAsync(Cancel);
            Assert.Equal(entityId, entity.Id);
            Assert.InRange(entity.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
            Assert.Equal(201, (await context.IdempotencyKeys.SingleAsync(Cancel)).ResponseStatus);
            Assert.Equal("<key/>", (await context.DataProtectionKeys.SingleAsync(Cancel)).Xml);
            Assert.Equal(1, (await context.PlatformStates.SingleAsync(Cancel)).Epoch);
            Assert.Equal(0, (await context.StreamHeads.SingleAsync(h => h.StreamId == "ledger", Cancel)).Version);

            var session = await context.Sessions.SingleAsync(Cancel);
            Assert.Equal(sessionId, session.Id);
            session.LastSeenAt = now.AddMinutes(1);
            await context.SaveChangesAsync(Cancel);
            context.Sessions.Remove(session);
            await context.SaveChangesAsync(Cancel);
            Assert.Empty(await context.Sessions.ToListAsync(Cancel));
        }
    }

    // The API role may move a stream head, but the reference schema refuses a version that has no event.
    [Fact]
    public async Task A_stream_head_cannot_move_without_its_event()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);
        await using var context = database.Context(database.As("tg_api_login", ApiPassword));
        (await context.StreamHeads.SingleAsync(h => h.StreamId == "ledger", Cancel)).Version = 1;

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancel));

        var error = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Contains("stream_heads_version_has_event", error.MessageText, StringComparison.Ordinal);
    }

    // Experiment E1 (plan section 23): 256-bit amounts survive EF Core and Npgsql without loss.
    [Fact]
    public async Task A_256_bit_amount_is_stored_and_read_exactly_through_EF_Core()
    {
        var database = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(database.Migrator, "CREATE TABLE e1_amounts (id int PRIMARY KEY, amount numeric(78,0) NOT NULL)");
        var largest = BigInteger.Pow(2, 256) - 1;
        BigInteger[] amounts = [BigInteger.Zero, BigInteger.One, BigInteger.Pow(2, 128), largest];
        var options = new DbContextOptionsBuilder<AmountContext>().UseNpgsql(database.Migrator).Options;

        await using (var context = new AmountContext(options))
        {
            context.AddRange(amounts.Select((amount, i) => new Amount { Id = i, Value = amount }));
            await context.SaveChangesAsync(Cancel);
        }

        await using (var context = new AmountContext(options))
        {
            Assert.Equal(amounts, await context.Set<Amount>().OrderBy(a => a.Id).Select(a => a.Value).ToListAsync(Cancel));
        }

        Assert.Equal(
            ["115792089237316195423570985008687907853269984665640564039457584007913129639935"],
            await database.QueryAsync("SELECT amount::text FROM e1_amounts WHERE id = 3"));
    }

    private sealed class Amount
    {
        public int Id { get; set; }

        public BigInteger Value { get; set; }
    }

    private sealed class AmountContext(DbContextOptions<AmountContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Amount>(table =>
            {
                table.ToTable("e1_amounts");
                table.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
                table.Property(a => a.Value).HasColumnName("amount").HasColumnType("numeric(78,0)");
            });
    }

    [Fact]
    public async Task Each_service_role_holds_exactly_the_table_privileges_listed_here()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        Assert.Equal(
            [
                "accounts: INSERT SELECT",
                "assets: INSERT SELECT",
                "data_protection_keys: INSERT SELECT",
                "domain_events: INSERT SELECT",
                "entities: INSERT SELECT",
                "idempotency_keys: INSERT SELECT",
                "import_batches: INSERT SELECT",
                "ingestion_receipts: INSERT SELECT",
                "platform_state: SELECT",
                "quarantine: INSERT SELECT",
                "relationship_observations: INSERT SELECT",
                "sessions: DELETE INSERT SELECT UPDATE",
                "stream_heads: SELECT",
                "transfers: INSERT SELECT",
                "visibility_intervals: INSERT SELECT",
            ],
            await Privileges(database, "tg_api_login"));
        Assert.Equal(["platform_state: SELECT", "stream_heads: SELECT"], await Privileges(database, "tg_graph_login"));

        // Column grants do not show as table privileges.
        Assert.Equal(["stream_heads.version", "visibility_intervals.to_version"], await database.QueryAsync("""
            SELECT table_name || '.' || column_name FROM information_schema.column_privileges
            WHERE grantee IN ('tg_api', 'tg_graph') AND privilege_type = 'UPDATE' AND table_name <> 'sessions'
            ORDER BY 1
            """));
    }

    [Theory]
    [InlineData("tg_api_login", "UPDATE entities SET display_name = 'x'")]
    [InlineData("tg_api_login", "DELETE FROM idempotency_keys")]
    [InlineData("tg_api_login", "UPDATE platform_state SET epoch = 2")]
    [InlineData("tg_api_login", "CREATE TABLE intruder (x int)")]
    [InlineData("tg_graph_login", "SELECT * FROM entities")]
    [InlineData("tg_graph_login", "SELECT * FROM sessions")]
    [InlineData("tg_graph_login", "UPDATE stream_heads SET version = 9")]
    public async Task A_service_role_is_refused_what_it_was_not_given(string role, string sql)
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);
        var login = database.As(role, role == "tg_api_login" ? ApiPassword : GraphPassword);

        var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(login, sql));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task A_new_password_replaces_the_old_one()
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);

        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords with { Api = "test-only-rotated" }, Cancel);

        await PostgresFixture.ExecuteAsync(database.As("tg_api_login", "test-only-rotated"), "SELECT 1");
        NpgsqlConnection.ClearAllPools();
        var error = await Assert.ThrowsAsync<PostgresException>(
            () => PostgresFixture.ExecuteAsync(database.As("tg_api_login", ApiPassword), "SELECT 1"));
        Assert.Equal(PostgresErrorCodes.InvalidPassword, error.SqlState);

        // The login roles are shared by every database of this server: put the value back for the other tests.
        await DatabaseMigrator.MigrateAsync(database.Migrator, Passwords, Cancel);
    }

    private static Task<List<string>> Privileges(TestDatabase database, string role) =>
        database.QueryAsync($"""
            SELECT c.relname || ': ' || string_agg(p, ' ' ORDER BY p)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace AND n.nspname = 'public'
            CROSS JOIN unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER']) p
            WHERE c.relkind = 'r' AND has_table_privilege('{role}', c.oid, p)
            GROUP BY c.relname ORDER BY c.relname COLLATE "C"
            """);
}

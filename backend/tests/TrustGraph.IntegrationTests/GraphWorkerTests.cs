using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using TrustGraph.Contracts.V1;
using TrustGraph.Infrastructure;

namespace TrustGraph.IntegrationTests;

/// <summary>The graph worker as a real process, against a real database and the real engine library.</summary>
public sealed class GraphWorkerTests(PostgresFixture postgres)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Status_says_every_stream_is_empty_and_the_worker_is_ready()
    {
        await using var worker = await Worker.StartAsync(postgres);

        var status = await worker.StatusAsync();

        Assert.True(status.Ready);
        Assert.Equal(1u, status.Epoch);
        Assert.Equal(
            [Contracts.V1.Stream.Ledger, Contracts.V1.Stream.Reference, Contracts.V1.Stream.Chain1],
            status.Streams.Select(s => s.Stream));
        Assert.All(status.Streams, s =>
        {
            Assert.Equal(0ul, s.AppliedVersion);
            Assert.Equal(0ul, s.HeadVersion);
            Assert.False(s.Halted);
        });
        Assert.Equal(HttpStatusCode.OK, await worker.HealthAsync("ready"));
    }

    [Fact]
    public async Task Every_request_reads_the_native_engine_and_logs_it_under_the_callers_trace()
    {
        await using var worker = await Worker.StartAsync(postgres);
        const string trace = "4bf92f3577b34da6a3ce929d0e0e4736";

        await worker.StatusAsync(headers: new Metadata
        {
            { "authorization", $"Bearer {worker.Token}" },
            { "traceparent", $"00-{trace}-00f067aa0ba902b7-01" },
        });

        await worker.WaitForOutputAsync(line => line.Contains(trace, StringComparison.Ordinal)
            && line.Contains("0 edges, 0 accounts, 0 intervals, 32 bytes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer not-the-token-not-the-token-not-the-token")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer ")]
    public async Task Every_call_needs_the_service_token(string? authorization)
    {
        await using var worker = await Worker.StartAsync(postgres);
        var headers = new Metadata();
        if (authorization is not null)
        {
            headers.Add("authorization", authorization);
        }

        var client = worker.Client;
        Func<Task>[] calls =
        [
            async () => await client.GetStatusAsync(new GetStatusRequest(), headers, cancellationToken: Cancel),
            async () => await client.GetNeighborhoodAsync(new GetNeighborhoodRequest(), headers, cancellationToken: Cancel),
            async () => await client.FindPathsAsync(new FindPathsRequest(), headers, cancellationToken: Cancel),
        ];

        foreach (var call in calls)
        {
            var error = await Assert.ThrowsAsync<RpcException>(call);
            Assert.Equal(StatusCode.Unauthenticated, error.StatusCode);
        }
    }

    [Fact]
    public async Task The_previous_token_is_accepted_while_a_new_one_is_rolled_out()
    {
        await using var worker = await Worker.StartAsync(postgres);

        var status = await worker.StatusAsync(token: worker.PreviousToken);

        Assert.True(status.Ready);
    }

    [Fact]
    public async Task Queries_of_later_phases_answer_unimplemented()
    {
        await using var worker = await Worker.StartAsync(postgres);
        var headers = new Metadata { { "authorization", $"Bearer {worker.Token}" } };

        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await worker.Client.GetNeighborhoodAsync(new GetNeighborhoodRequest(), headers, cancellationToken: Cancel));

        Assert.Equal(StatusCode.Unimplemented, error.StatusCode);
    }

    [Fact]
    public async Task A_stream_head_the_graph_has_not_applied_makes_the_worker_not_ready()
    {
        await using var worker = await Worker.StartAsync(postgres);
        await PostgresFixture.ExecuteAsync(worker.Database.Superuser, """
            BEGIN;
            UPDATE stream_heads SET version = 1 WHERE stream_id = 'ledger';
            INSERT INTO domain_events (event_id, stream_id, version, type, schema_version, recorded_at, trace_id, payload_bytes)
            VALUES (gen_random_uuid(), 'ledger', 1, 'TransferRecorded', 1, now(), 'test', '\x7b7d');
            COMMIT;
            """);

        var status = await worker.StatusAsync();

        Assert.False(status.Ready);
        var ledger = status.Streams.Single(s => s.Stream == Contracts.V1.Stream.Ledger);
        Assert.Equal(1ul, ledger.HeadVersion);
        Assert.Equal(0ul, ledger.AppliedVersion);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await worker.HealthAsync("ready"));
    }

    [Fact]
    public async Task An_unreachable_database_makes_the_call_unavailable_but_leaves_the_process_live()
    {
        await using var worker = await Worker.StartAsync(postgres, environment =>
            environment["TG_DATABASE"] = "Host=127.0.0.1;Port=1;Database=none;Username=tg_graph_login;Timeout=3");

        var error = await Assert.ThrowsAsync<RpcException>(async () => await worker.StatusAsync());

        Assert.Equal(StatusCode.Unavailable, error.StatusCode);
        Assert.DoesNotContain("127.0.0.1", error.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await worker.HealthAsync("ready"));
        Assert.Equal(HttpStatusCode.OK, await worker.HealthAsync("live"));
    }

    [Fact]
    public async Task A_failing_native_call_makes_the_call_unavailable_but_leaves_the_process_live()
    {
        await using var worker = await Worker.StartAsync(postgres, directory: TestEnvironment.WithFaultyEngine());

        var error = await Assert.ThrowsAsync<RpcException>(async () => await worker.StatusAsync());

        Assert.Equal(StatusCode.Unavailable, error.StatusCode);
        Assert.DoesNotContain("injected", error.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await worker.HealthAsync("ready"));
        Assert.Equal(HttpStatusCode.OK, await worker.HealthAsync("live"));
        await worker.WaitForOutputAsync(line => line.Contains("injected failure", StringComparison.Ordinal));
    }

    // Experiment E2: gRPC over cleartext HTTP/2 on one port, health over HTTP/1.1 on another.
    [Fact]
    public async Task Each_port_speaks_only_its_own_protocol()
    {
        await using var worker = await Worker.StartAsync(postgres);
        using var client = new HttpClient();

        using var overHttp11 = await client.GetAsync(new Uri($"http://127.0.0.1:{worker.GrpcPort}/health/live"), Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, overHttp11.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{worker.HealthPort}/health/live")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request, Cancel));
    }

    [Theory]
    [InlineData("TG_SERVICE_TOKEN_FILE", null, "TG_SERVICE_TOKEN_FILE")]
    [InlineData("TG_SERVICE_TOKEN_FILE", "too-short", "32 characters")]
    [InlineData("TG_DATABASE", null, "TG_DATABASE")]
    [InlineData("TG_GRPC_PORT", "not-a-port", "TG_GRPC_PORT")]
    public async Task A_missing_or_weak_setting_stops_the_worker_at_start(string name, string? value, string expected)
    {
        var database = await postgres.CreateDatabaseAsync();
        using var secrets = new SecretFiles();
        var environment = Worker.Environment(database, secrets, TestEnvironment.Token(), TestEnvironment.Token());
        if (value is null)
        {
            environment.Remove(name);
        }
        else
        {
            environment[name] = name.EndsWith("_FILE", StringComparison.Ordinal) ? secrets.Write("changed", value) : value;
        }

        await using var process = ServiceProcess.Start(
            TestEnvironment.OutputOf("TrustGraph.GraphWorker"), "TrustGraph.GraphWorker.dll", environment);

        Assert.Equal(1, await process.WaitForExitAsync(Cancel));
        Assert.Contains(expected, process.Output, StringComparison.Ordinal);
    }

    private sealed class Worker : IAsyncDisposable
    {
        private ServiceProcess _process = null!;
        private SecretFiles _secrets = null!;
        private GrpcChannel _channel = null!;

        public TestDatabase Database { get; private set; } = null!;

        public string Token { get; } = TestEnvironment.Token();

        public string PreviousToken { get; } = TestEnvironment.Token();

        public int GrpcPort { get; private set; }

        public int HealthPort { get; private set; }

        public GraphQuery.GraphQueryClient Client { get; private set; } = null!;

        public static Dictionary<string, string> Environment(TestDatabase database, SecretFiles secrets, string token, string previous)
        {
            var environment = new Dictionary<string, string>
            {
                ["TG_SERVICE_TOKEN_FILE"] = secrets.Write("service-token", token + "\n"),
                ["TG_SERVICE_TOKEN_PREVIOUS_FILE"] = secrets.Write("previous-token", previous),
                ["TG_GRPC_PORT"] = TestEnvironment.FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TG_HEALTH_PORT"] = TestEnvironment.FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            TestEnvironment.AddDatabase(environment, secrets, database.As("tg_graph_login", "test-only-graph"));
            return environment;
        }

        public static async Task<Worker> StartAsync(
            PostgresFixture postgres, Action<Dictionary<string, string>>? change = null, string? directory = null)
        {
            var worker = new Worker { _secrets = new SecretFiles(), Database = await postgres.CreateDatabaseAsync() };
            await DatabaseMigrator.MigrateAsync(
                worker.Database.Migrator, new ServicePasswords("test-only-api", "test-only-graph"), Cancel);

            var environment = Environment(worker.Database, worker._secrets, worker.Token, worker.PreviousToken);
            change?.Invoke(environment);
            worker.GrpcPort = int.Parse(environment["TG_GRPC_PORT"], System.Globalization.CultureInfo.InvariantCulture);
            worker.HealthPort = int.Parse(environment["TG_HEALTH_PORT"], System.Globalization.CultureInfo.InvariantCulture);
            worker._process = ServiceProcess.Start(
                directory ?? TestEnvironment.OutputOf("TrustGraph.GraphWorker"), "TrustGraph.GraphWorker.dll", environment);
            await worker._process.WaitUntilLiveAsync(worker.HealthPort, Cancel);

            worker._channel = GrpcChannel.ForAddress($"http://127.0.0.1:{worker.GrpcPort}");
            worker.Client = new GraphQuery.GraphQueryClient(worker._channel);
            return worker;
        }

        public async Task<GetStatusResponse> StatusAsync(string? token = null, Metadata? headers = null) =>
            await Client.GetStatusAsync(
                new GetStatusRequest(),
                headers ?? new Metadata { { "authorization", $"Bearer {token ?? Token}" } },
                DateTime.UtcNow.AddSeconds(30),
                Cancel);

        public async Task<HttpStatusCode> HealthAsync(string check)
        {
            using var client = new HttpClient();
            using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{HealthPort}/health/{check}"), Cancel);
            return response.StatusCode;
        }

        // Log lines arrive through a pipe, a moment after the answer does.
        public async Task WaitForOutputAsync(Func<string, bool> matches)
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                if (_process.Output.Split('\n').Any(matches))
                {
                    return;
                }

                await Task.Delay(100, Cancel);
            }

            Assert.Fail($"No such log line in:\n{_process.Output}");
        }

        public async ValueTask DisposeAsync()
        {
            _channel?.Dispose();
            await _process.DisposeAsync();
            _secrets.Dispose();
        }
    }
}

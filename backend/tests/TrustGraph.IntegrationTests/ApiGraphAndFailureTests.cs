using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Npgsql;
using TrustGraph.Infrastructure;

namespace TrustGraph.IntegrationTests;

/// <summary>The path to the native engine, and what a caller sees when something behind the API fails.</summary>
public sealed class ApiGraphAndFailureTests(SharedApi shared, PostgresFixture postgres) : IClassFixture<SharedApi>
{
    private const string Ada = """{"kind":"person","displayName":"Ada"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private FakeIdentityProvider Identity => shared.Identity;

    private string Analyst => Identity.Token("analyst", ["analyst"]);

    private Task<Api> StartAsync(Dictionary<string, string> settings) =>
        Api.StartAsync(postgres, Identity, settings, cancellationToken: Cancel);

    // Request -> API -> gRPC -> worker -> C ABI -> C++, followed by one trace ID.
    [Fact]
    public async Task Status_comes_from_the_native_engine_under_the_callers_trace()
    {
        const string trace = "5f4c1e9d0b7a4c2f9a1d3e5b7c9f0a12";

        using var response = await shared.Api.StatusAsync(Analyst, $"00-{trace}-00f067aa0ba902b7-01", Cancel);

        var text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}\n{shared.Api.Output}");
        var status = JsonDocument.Parse(text).RootElement;
        Assert.True(status.GetProperty("ready").GetBoolean());
        Assert.Equal("""{"epoch":1,"streams":{"ledger":0,"reference":0,"chain:1":0}}""",
            status.GetProperty("watermark").GetRawText());
        Assert.Equal(
            WatermarkToken.Encode(1, new Dictionary<string, long> { ["ledger"] = 0, ["reference"] = 0, ["chain:1"] = 0 }),
            status.GetProperty("watermarkToken").GetString());
        Assert.Equal(3, status.GetProperty("streams").GetArrayLength());

        await WaitForAsync(() => shared.Api.WorkerOutput.Split('\n').Any(line =>
            line.Contains(trace, StringComparison.Ordinal)
            && line.Contains("0 edges, 0 accounts, 0 intervals, 32 bytes", StringComparison.Ordinal)),
            () => shared.Api.WorkerOutput);
    }

    [Fact]
    public async Task A_failing_native_call_is_unavailable_never_an_empty_graph()
    {
        await using var api = await Api.StartAsync(
            postgres, Identity, workerDirectory: TestEnvironment.WithFaultyEngine(), cancellationToken: Cancel);

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        var problem = await Api.ProblemAsync(response, 503, Cancel);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.False(problem.TryGetProperty("streams", out _));
        Assert.DoesNotContain("injected", problem.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("injected failure", api.WorkerOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_worker_at_all_is_unavailable_and_leaves_ingestion_working()
    {
        await using var api = await StartAsync(new() { ["GRAPH_GRPC_ADDRESS"] = $"http://localhost:{TestEnvironment.FreePort()}" });

        using var status = await api.StatusAsync(Analyst, cancellationToken: Cancel);
        using var created = await api.CreateEntityAsync(
            Identity.Token("i", ["ingest"]), "k1", Ada, cancellationToken: Cancel);

        await Api.ProblemAsync(status, 503, Cancel);
        Assert.NotNull(status.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    // Experiment E3, first half: UNAVAILABLE is retried. Compose later checks that a retry reaches another worker.
    [Fact]
    public async Task A_worker_that_answers_unavailable_is_asked_again()
    {
        await using var worker = await ScriptedWorker.StartAsync(failures: 2);
        await using var api = await StartAsync(new() { ["GRAPH_GRPC_ADDRESS"] = worker.Address });

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, worker.Calls);
        Assert.StartsWith("Bearer ", worker.Authorization, StringComparison.Ordinal);
        var status = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel)).RootElement;
        Assert.Equal("""{"epoch":7,"streams":{"ledger":5,"reference":3,"chain:1":456}}""",
            status.GetProperty("watermark").GetRawText());
        Assert.Equal("""{"streamId":"chain:1","appliedVersion":456,"headVersion":456,"halted":true}""",
            status.GetProperty("streams")[2].GetRawText());
    }

    [Fact]
    public async Task A_worker_that_stays_unavailable_is_given_up_on()
    {
        await using var worker = await ScriptedWorker.StartAsync(failures: int.MaxValue);
        await using var api = await StartAsync(new() { ["GRAPH_GRPC_ADDRESS"] = worker.Address });

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        await Api.ProblemAsync(response, 503, Cancel);
        Assert.Equal(4, worker.Calls);
    }

    [Fact]
    public async Task A_call_the_worker_has_started_to_answer_is_not_repeated()
    {
        await using var worker = await ScriptedWorker.StartAsync(failures: 1, commits: true);
        await using var api = await StartAsync(new() { ["GRAPH_GRPC_ADDRESS"] = worker.Address });

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        await Api.ProblemAsync(response, 503, Cancel);
        Assert.Equal(1, worker.Calls);
    }

    [Fact]
    public async Task A_worker_that_does_not_answer_is_cut_off_at_the_deadline()
    {
        await using var worker = await ScriptedWorker.StartAsync(delay: TimeSpan.FromSeconds(30));
        await using var api = await StartAsync(new()
        {
            ["GRAPH_GRPC_ADDRESS"] = worker.Address,
            ["TG_GRAPH_DEADLINE_SECONDS"] = "1",
        });
        var waited = Stopwatch.StartNew();

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        await Api.ProblemAsync(response, 503, Cancel);
        Assert.InRange(waited.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_wrong_service_token_is_the_servers_fault_not_the_callers()
    {
        using var secrets = new SecretFiles();
        await using var api = await StartAsync(new()
        {
            ["TG_SERVICE_TOKEN_FILE"] = secrets.Write("other", TestEnvironment.Token()),
        });

        using var response = await api.StatusAsync(Analyst, cancellationToken: Cancel);

        await Api.ProblemAsync(response, 503, Cancel);
    }

    [Fact]
    public async Task A_database_that_cannot_be_reached_is_unavailable_and_not_ready()
    {
        await using var api = await StartAsync(new()
        {
            ["TG_DATABASE"] = $"Host=127.0.0.1;Port={TestEnvironment.FreePort()};Database=x;Username=x;Timeout=2",
        });

        using var created = await api.CreateEntityAsync(
            Identity.Token("i", ["ingest"]), "k1", Ada, cancellationToken: Cancel);
        using var ready = await api.Client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel);
        using var live = await api.Client.GetAsync(new Uri("/health/live", UriKind.Relative), Cancel);

        await Api.ProblemAsync(created, 503, Cancel);
        Assert.NotNull(created.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public async Task Health_needs_no_token()
    {
        using var live = await shared.Api.Client.GetAsync(new Uri("/health/live", UriKind.Relative), Cancel);
        using var ready = await shared.Api.Client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (live.StatusCode, ready.StatusCode));
    }

    // Anyone may ask whether the API is ready, so asking must not cost the database a connection each time.
    [Fact]
    public async Task Readiness_asks_the_database_once_however_many_ask_it()
    {
        await using var api = await StartAsync([]);
        var database = new NpgsqlConnectionStringBuilder(api.Setting("TG_DATABASE"));
        using var link = new Link(database.Host!, database.Port);
        (database.Host, database.Port) = ("127.0.0.1", link.Port);
        await api.RestartAsync(new Dictionary<string, string> { ["TG_DATABASE"] = database.ConnectionString }, Cancel);
        await Task.Delay(TimeSpan.FromSeconds(1.5), Cancel); // whatever was answered while starting is out of date
        var before = link.Accepted;

        var answers = await Task.WhenAll(Enumerable.Range(0, 40)
            .Select(_ => api.Client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel)));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        Assert.InRange(link.Accepted - before, 0, 2);
    }

    [Fact]
    public async Task Too_many_requests_from_one_principal_are_refused_for_a_while()
    {
        await using var api = await StartAsync(new() { ["TG_RATE_LIMIT_PER_MINUTE"] = "3" });
        var busy = Identity.Token("busy", ["analyst"]);
        for (var i = 0; i < 3; i++)
        {
            using var allowed = await api.StatusAsync(busy, cancellationToken: Cancel);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await api.StatusAsync(busy, cancellationToken: Cancel);
        using var other = await api.StatusAsync(Identity.Token("quiet", ["analyst"]), cancellationToken: Cancel);
        using var live = await api.Client.GetAsync(new Uri("/health/live", UriKind.Relative), Cancel);

        await Api.ProblemAsync(refused, 429, Cancel);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (other.StatusCode, live.StatusCode));
    }

    // Behind a proxy every request comes from one address. Only that proxy may say who the caller really is.
    [Theory]
    [InlineData(null, "203.0.113.{0}", new[] { 401, 401, 429 })]
    [InlineData("127.0.0.0/8", "203.0.113.{0}", new[] { 401, 401, 401 })]
    [InlineData("127.0.0.0/8", "203.0.113.{0}, 198.51.100.7", new[] { 401, 401, 429 })]
    [InlineData("10.0.0.0/8", "203.0.113.{0}", new[] { 401, 401, 429 })]
    // One IPv6 caller commonly holds a whole /64, so that is what is counted. IPv4 written as IPv6 is still IPv4.
    [InlineData("127.0.0.0/8", "2001:db8:1:2::{0}", new[] { 401, 401, 429 })]
    [InlineData("127.0.0.0/8", "2001:db8:1:{0}::1", new[] { 401, 401, 401 })]
    [InlineData("127.0.0.0/8", "::ffff:203.0.113.{0}", new[] { 401, 401, 401 })]
    public async Task A_callers_address_is_taken_only_from_the_trusted_proxy(string? network, string header, int[] expected)
    {
        var settings = new Dictionary<string, string> { ["TG_RATE_LIMIT_PER_MINUTE"] = "2" };
        if (network is not null)
        {
            settings["TG_TRUSTED_PROXY_NETWORK"] = network;
        }

        await using var api = await StartAsync(settings);
        var statuses = new List<int>();

        for (var i = 1; i <= 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/graph/status");
            request.Headers.Add("X-Forwarded-For", string.Format(CultureInfo.InvariantCulture, header, i));
            using var response = await api.Client.SendAsync(request, Cancel);
            statuses.Add((int)response.StatusCode);
        }

        Assert.Equal(expected, statuses);
    }

    [Theory]
    [InlineData("TG_TRUSTED_PROXY_NETWORK", "10.0.0.1")]
    [InlineData("TG_OIDC_ISSUER", "")]
    [InlineData("TG_OIDC_AUDIENCE", "")]
    [InlineData("TG_OIDC_ALLOW_HTTP", "")]
    [InlineData("GRAPH_GRPC_ADDRESS", "localhost:8081")]
    [InlineData("TG_RATE_LIMIT_PER_MINUTE", "0")]
    [InlineData("TG_PUBLIC_ORIGIN", "http://app.example.test")]
    [InlineData("TG_PUBLIC_ORIGIN", "https://app.example.test/path")]
    [InlineData("TG_OIDC_CLIENT_ID", "")]
    [InlineData("TG_OIDC_CLIENT_SECRET_FILE", "/nowhere")]
    [InlineData("TG_DATA_PROTECTION_CERTIFICATE_FILE", "/nowhere")]
    public async Task A_missing_or_unusable_setting_stops_the_start(string name, string value)
    {
        using var secrets = new SecretFiles();
        var environment = new Dictionary<string, string>(SignIn.Settings(secrets))
        {
            ["TG_HTTP_PORT"] = TestEnvironment.FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["TG_SERVICE_TOKEN_FILE"] = secrets.Write("token", TestEnvironment.Token()),
            ["GRAPH_GRPC_ADDRESS"] = "http://localhost:8081",
            ["TG_OIDC_ISSUER"] = "http://127.0.0.1:1/realms/test",
            ["TG_OIDC_AUDIENCE"] = FakeIdentityProvider.Audience,
            ["TG_OIDC_ALLOW_HTTP"] = "true",
            ["TG_DATABASE"] = "Host=127.0.0.1;Username=x",
            ["TG_DATABASE_PASSWORD_FILE"] = secrets.Write("password", "x"),
        };
        environment[name] = value;
        await using var api = ServiceProcess.Start(
            TestEnvironment.OutputOf("TrustGraph.Api"), "TrustGraph.Api.dll", environment);

        var exit = await api.WaitForExitAsync(Cancel);

        Assert.Equal(1, exit);
        Assert.Contains("The API cannot start:", api.Output, StringComparison.Ordinal);
    }

    private static async Task WaitForAsync(Func<bool> met, Func<string> context)
    {
        var waited = Stopwatch.StartNew();
        while (!met())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), $"Not seen in the output:\n{context()}");
            await Task.Delay(100, Cancel);
        }
    }
}

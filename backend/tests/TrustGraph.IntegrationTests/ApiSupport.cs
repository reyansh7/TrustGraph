using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TrustGraph.Contracts.V1;
using TrustGraph.Infrastructure;

namespace TrustGraph.IntegrationTests;

/// <summary>An identity provider in this process: a discovery document, a key set and the tokens it signs.</summary>
internal sealed class FakeIdentityProvider : IAsyncDisposable
{
    private static readonly string[] CodeOnly = ["code"];
    private static readonly string[] PublicSubjects = ["public"];
    private static readonly string[] SigningAlgorithms = ["RS256"];
    public const string Audience = "trustgraph-api";

    private readonly WebApplication _app;
    private readonly RSA _rsa;
    private readonly RsaSecurityKey _key;

    private FakeIdentityProvider(WebApplication app, RSA rsa, RsaSecurityKey key, string issuer)
    {
        _app = app;
        _rsa = rsa;
        _key = key;
        Issuer = issuer;
    }

    public string Issuer { get; }

    public string MetadataUrl => Issuer + "/.well-known/openid-configuration";

    public static async Task<FakeIdentityProvider> StartAsync()
    {
        var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test-key" };
        var issuer = $"http://127.0.0.1:{TestEnvironment.FreePort()}/realms/test";

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(new Uri(issuer).GetLeftPart(UriPartial.Authority));
        var app = builder.Build();
        app.MapGet("/realms/test/.well-known/openid-configuration", () => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = issuer,
            ["jwks_uri"] = issuer + "/keys",
            ["authorization_endpoint"] = issuer + "/authorize",
            ["token_endpoint"] = issuer + "/token",
            ["end_session_endpoint"] = issuer + "/logout",
            ["response_types_supported"] = CodeOnly,
            ["subject_types_supported"] = PublicSubjects,
            ["id_token_signing_alg_values_supported"] = SigningAlgorithms,
        }));
        var published = key.Rsa.ExportParameters(includePrivateParameters: false);
        app.MapGet("/realms/test/keys", () => Results.Json(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = key.KeyId,
                    n = Base64UrlEncoder.Encode(published.Modulus),
                    e = Base64UrlEncoder.Encode(published.Exponent),
                },
            },
        }));
        var provider = new FakeIdentityProvider(app, rsa, key, issuer);
        SignIn.Map(app, provider);
        await app.StartAsync();
        return provider;
    }

    /// <summary>A valid access token unless <paramref name="change"/> spoils it.</summary>
    public string Token(string subject, IReadOnlyList<string> roles, Action<SecurityTokenDescriptor>? change = null)
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = subject, ["roles"] = roles },
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        };
        change?.Invoke(descriptor);
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    /// <summary>The public key, as an attacker would use it to forge an HMAC signature.</summary>
    public byte[] PublicKey() => _rsa.ExportSubjectPublicKeyInfo();

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _rsa.Dispose();
    }
}

/// <summary>A stand-in graph worker that fails as often as a test asks.</summary>
internal sealed class ScriptedWorker : GraphQuery.GraphQueryBase, IAsyncDisposable
{
    private WebApplication? _app;
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public string Address { get; private set; } = "";

    public string? Authorization { get; private set; }

    /// <summary>How many calls answer UNAVAILABLE before one succeeds.</summary>
    public int Failures { get; init; }

    public TimeSpan Delay { get; init; }

    /// <summary>A failing call sends its response headers first, which commits it: gRPC may not repeat it.</summary>
    public bool CommitsBeforeFailing { get; init; }

    public static async Task<ScriptedWorker> StartAsync(int failures = 0, TimeSpan delay = default, bool commits = false)
    {
        var worker = new ScriptedWorker { Failures = failures, Delay = delay, CommitsBeforeFailing = commits };
        var port = TestEnvironment.FreePort();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ListenLocalhost(port, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(worker);
        var app = builder.Build();
        app.MapGrpcService<ScriptedWorker>();
        await app.StartAsync();
        worker._app = app;
        worker.Address = $"http://localhost:{port}";
        return worker;
    }

    public override async Task<GetStatusResponse> GetStatus(GetStatusRequest request, ServerCallContext context)
    {
        Authorization = context.RequestHeaders.GetValue("authorization");
        var call = Interlocked.Increment(ref _calls);
        await Task.Delay(Delay, context.CancellationToken);
        if (call <= Failures)
        {
            if (CommitsBeforeFailing)
            {
                await context.WriteResponseHeadersAsync([]);
            }

            throw new RpcException(new Status(StatusCode.Unavailable, "scripted"));
        }

        var response = new GetStatusResponse { Ready = true, Epoch = 7 };
        response.Streams.Add(new StreamStatus { Stream = Contracts.V1.Stream.Ledger, AppliedVersion = 5, HeadVersion = 6 });
        response.Streams.Add(new StreamStatus { Stream = Contracts.V1.Stream.Reference, AppliedVersion = 3, HeadVersion = 3 });
        response.Streams.Add(new StreamStatus { Stream = Contracts.V1.Stream.Chain1, AppliedVersion = 456, HeadVersion = 456, Halted = true });
        return response;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}

/// <summary>The API as a real process, with a migrated database and, unless told otherwise, a real graph worker.</summary>
internal sealed class Api : IAsyncDisposable
{
    private const string ApiPassword = "test-only-api";
    private const string GraphPassword = "test-only-graph";

    private readonly SecretFiles _secrets = new();
    private Dictionary<string, string> _values = [];
    private int _port;
    private ServiceProcess? _api;
    private ServiceProcess? _worker;

    public required TestDatabase Database { get; init; }

    public required FakeIdentityProvider Identity { get; init; }

    public HttpClient Client { get; private set; } = null!;

    public string Output => _api!.Output;

    public string WorkerOutput => _worker!.Output;

    public static async Task<Api> StartAsync(
        PostgresFixture postgres, FakeIdentityProvider identity, IReadOnlyDictionary<string, string>? settings = null,
        string? workerDirectory = null, CancellationToken cancellationToken = default)
    {
        var database = await postgres.CreateDatabaseAsync();
        await DatabaseMigrator.MigrateAsync(database.Migrator, new ServicePasswords(ApiPassword, GraphPassword), cancellationToken);
        var api = new Api { Database = database, Identity = identity };
        try
        {
            await api.LaunchAsync(settings ?? new Dictionary<string, string>(), workerDirectory, cancellationToken);
            return api;
        }
        catch
        {
            await api.DisposeAsync();
            throw;
        }
    }

    private async Task LaunchAsync(IReadOnlyDictionary<string, string> settings, string? workerDirectory,
        CancellationToken cancellationToken)
    {
        var token = TestEnvironment.Token();
        var address = settings.GetValueOrDefault("GRAPH_GRPC_ADDRESS");
        if (address is null)
        {
            var grpcPort = TestEnvironment.FreePort();
            var healthPort = TestEnvironment.FreePort();
            var environment = new Dictionary<string, string>
            {
                ["TG_SERVICE_TOKEN_FILE"] = _secrets.Write("worker-token", token),
                ["TG_GRPC_PORT"] = grpcPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TG_HEALTH_PORT"] = healthPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            TestEnvironment.AddDatabase(environment, _secrets, Database.As("tg_graph_login", GraphPassword));
            _worker = ServiceProcess.Start(
                workerDirectory ?? TestEnvironment.OutputOf("TrustGraph.GraphWorker"), "TrustGraph.GraphWorker.dll", environment);
            await _worker.WaitUntilLiveAsync(healthPort, cancellationToken);
            address = $"http://localhost:{grpcPort}";
        }

        _port = TestEnvironment.FreePort();
        var values = new Dictionary<string, string>(SignIn.Settings(_secrets))
        {
            ["TG_HTTP_PORT"] = _port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["TG_SERVICE_TOKEN_FILE"] = _secrets.Write("api-token", token),
            ["GRAPH_GRPC_ADDRESS"] = address,
            ["TG_OIDC_ISSUER"] = Identity.Issuer,
            ["TG_OIDC_AUDIENCE"] = FakeIdentityProvider.Audience,
            ["TG_OIDC_ALLOW_HTTP"] = "true",
        };
        TestEnvironment.AddDatabase(values, _secrets, Database.As("tg_api_login", ApiPassword));
        foreach (var (name, value) in settings)
        {
            values[name] = value;
        }

        _values = values;
        // Follows no redirect and keeps no cookie: the tests do both themselves.
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{_port}"),
        };
        await RestartAsync(cancellationToken: cancellationToken);
    }

    public string Setting(string name) => _values[name];

    /// <summary>Stops the API, if it runs, and starts it again on the same port, database and secrets.</summary>
    public async Task RestartAsync(IReadOnlyDictionary<string, string>? changes = null,
        CancellationToken cancellationToken = default)
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        foreach (var (name, value) in changes ?? new Dictionary<string, string>())
        {
            _values[name] = value;
        }

        _api = ServiceProcess.Start(TestEnvironment.OutputOf("TrustGraph.Api"), "TrustGraph.Api.dll", _values);
        await _api.WaitUntilLiveAsync(_port, cancellationToken);
    }

    public Task<HttpResponseMessage> CreateEntityAsync(string token, string? key, string body,
        string contentType = "application/json", CancellationToken cancellationToken = default)
    {
        var request = Request(HttpMethod.Post, "/api/v1/entities", token);
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return Client.SendAsync(request, cancellationToken);
    }

    public Task<HttpResponseMessage> StatusAsync(string token, string? traceparent = null,
        CancellationToken cancellationToken = default)
    {
        var request = Request(HttpMethod.Get, "/api/v1/graph/status", token);
        if (traceparent is not null)
        {
            request.Headers.Add("traceparent", traceparent);
        }

        return Client.SendAsync(request, cancellationToken);
    }

    public static HttpRequestMessage Request(HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    /// <summary>Asserts the status and the RFC 9457 shape, and returns the problem.</summary>
    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, int status,
        CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True((int)response.StatusCode == status, $"Expected {status}, got {(int)response.StatusCode}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(text).RootElement;
        Assert.Equal(status, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("type").GetString()));
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("title").GetString()));
        Assert.Matches("^[0-9a-f]{32}$", problem.GetProperty("traceId").GetString());
        return problem;
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        if (_worker is not null)
        {
            await _worker.DisposeAsync();
        }

        _secrets.Dispose();
    }
}

/// <summary>One API, worker and identity provider shared by the tests that need no special configuration.</summary>
public sealed class SharedApi(PostgresFixture postgres) : IAsyncLifetime
{
    internal FakeIdentityProvider Identity { get; private set; } = null!;

    internal Api Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Identity = await FakeIdentityProvider.StartAsync();
        Api = await Api.StartAsync(postgres, Identity);
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
        await Identity.DisposeAsync();
    }
}

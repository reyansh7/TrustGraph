using System.Buffers.Text;
using System.Net;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace TrustGraph.IntegrationTests;

/// <summary>Who gets in: every operation is refused unless a trusted token carries the named role.</summary>
public sealed class ApiAuthorizationTests(SharedApi shared, PostgresFixture postgres) : IClassFixture<SharedApi>
{
    private const string Entity = """{"kind":"person","displayName":"Ada"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Api Api => shared.Api;

    private FakeIdentityProvider Identity => shared.Identity;

    [Theory]
    [InlineData("POST", "/api/v1/entities")]
    [InlineData("GET", "/api/v1/graph/status")]
    [InlineData("GET", "/api/v1/nothing-here")]
    public async Task Without_a_token_every_path_answers_401(string method, string path)
    {
        const string trace = "0af7651916cd43dd8448eb211c80319c";
        using var request = Api.Request(new HttpMethod(method), path, token: null);
        request.Headers.Add("traceparent", $"00-{trace}-b7ad6b7169203331-01");

        using var response = await Api.Client.SendAsync(request, Cancel);

        var problem = await Api.ProblemAsync(response, 401, Cancel);
        Assert.Equal(trace, problem.GetProperty("traceId").GetString());
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    public static TheoryData<string> Forgeries => new(
        "wrong issuer", "wrong audience", "expired", "not yet valid", "no expiry", "no subject", "empty subject",
        "other key", "unsigned", "signed with the public key");

    [Theory]
    [MemberData(nameof(Forgeries))]
    public async Task A_token_that_cannot_be_trusted_is_refused(string flaw)
    {
        using var otherIdentity = System.Security.Cryptography.RSA.Create(2048);
        var roles = new[] { "analyst", "ingest" };
        var token = flaw switch
        {
            "wrong issuer" => Identity.Token("u", roles, t => t.Issuer = "http://127.0.0.1:1/realms/other"),
            "wrong audience" => Identity.Token("u", roles, t => t.Audience = "trustgraph-web"),
            "expired" => Identity.Token("u", roles, t =>
            {
                t.IssuedAt = DateTime.UtcNow.AddMinutes(-20);
                t.NotBefore = t.IssuedAt;
                t.Expires = DateTime.UtcNow.AddMinutes(-10);
            }),
            "not yet valid" => Identity.Token("u", roles, t => t.NotBefore = DateTime.UtcNow.AddMinutes(4)),
            "no expiry" => Identity.Token("u", roles, t => t.Expires = null),
            "no subject" => Identity.Token("u", roles, t => t.Claims.Remove("sub")),
            "empty subject" => Identity.Token("", roles),
            "other key" => Identity.Token("u", roles, t => t.SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(otherIdentity) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256)),
            "unsigned" => Unsigned(Identity.Token("u", roles)),
            _ => Identity.Token("u", roles, t => t.SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Identity.PublicKey()) { KeyId = "test-key" }, SecurityAlgorithms.HmacSha256)),
        };

        using var response = await Api.StatusAsync(token, cancellationToken: Cancel);

        await Api.ProblemAsync(response, 401, Cancel);
    }

    [Theory]
    [InlineData("", 403, 403)]
    [InlineData("ingest", 201, 403)]
    [InlineData("analyst", 403, 200)]
    [InlineData("investigator admin auditor", 403, 403)]
    [InlineData("ingest analyst", 201, 200)]
    [InlineData("Ingest Analyst", 403, 403)]
    public async Task Each_operation_needs_its_own_role(string roles, int create, int status)
    {
        var token = Identity.Token("matrix", roles.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        using var created = await Api.CreateEntityAsync(token, Guid.NewGuid().ToString(), Entity, cancellationToken: Cancel);
        using var read = await Api.StatusAsync(token, cancellationToken: Cancel);

        Assert.Equal((create, status), ((int)created.StatusCode, (int)read.StatusCode));
        if (create == 403)
        {
            await Api.ProblemAsync(created, 403, Cancel);
        }
    }

    // Discovery only supplies the keys. Which issuer is trusted is a setting of the API.
    [Fact]
    public async Task The_trusted_issuer_is_the_configured_one_not_whatever_discovery_says()
    {
        const string configured = "https://id.example.test/realms/trustgraph";
        await using var api = await Api.StartAsync(postgres, Identity, new Dictionary<string, string>
        {
            ["TG_OIDC_ISSUER"] = configured,
            ["TG_OIDC_METADATA_URL"] = Identity.MetadataUrl,
        }, cancellationToken: Cancel);

        using var fromDiscovery = await api.StatusAsync(Identity.Token("u", ["analyst"]), cancellationToken: Cancel);
        using var fromSetting = await api.StatusAsync(
            Identity.Token("u", ["analyst"], t => t.Issuer = configured), cancellationToken: Cancel);

        Assert.Equal(HttpStatusCode.Unauthorized, fromDiscovery.StatusCode);
        // Seen to answer 503 twice, under load. The log says why, should it happen again.
        Assert.True(fromSetting.StatusCode == HttpStatusCode.OK, $"{fromSetting.StatusCode}. The API logged:\n{api.Output}");
    }

    private static string Unsigned(string token)
    {
        var header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}"""));
        return $"{header}.{token.Split('.')[1]}.";
    }
}

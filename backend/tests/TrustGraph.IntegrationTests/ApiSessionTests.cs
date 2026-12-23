using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace TrustGraph.IntegrationTests;

/// <summary>Browser sign-in: the code flow, the server-side session and protection against forged requests.</summary>
public sealed class ApiSessionTests(SharedApi shared, PostgresFixture postgres) : IClassFixture<SharedApi>
{
    private const string Ada = """{"kind":"person","displayName":"Ada"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Api Api => shared.Api;

    private readonly string _subject = Guid.NewGuid().ToString();

    private async Task<Browser> SignedInAsync(string roles = "ingest analyst")
    {
        var browser = new Browser(Api);
        await browser.SignInAsync(_subject, roles);
        await browser.SessionAsync();
        return browser;
    }

    private Task<List<string>> EntitiesAsync(string kindOfPrincipal = "session") => Api.Database.QueryAsync(
        $"SELECT display_name FROM entities WHERE ingested_by = '{Principal(kindOfPrincipal)}'");

    private string Principal(string kindOfPrincipal) =>
        JsonSerializer.Serialize(new[] { kindOfPrincipal, shared.Identity.Issuer, _subject });

    private string Sessions => $"FROM sessions WHERE subject = '{_subject}'";

    [Fact]
    public async Task Sign_in_is_a_code_request_with_PKCE_back_to_the_public_origin()
    {
        var address = await new Browser(Api).StartSignInAsync();

        var query = QueryHelpers.ParseQuery(address.Query);
        Assert.StartsWith(shared.Identity.Issuer + "/authorize", address.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(SignIn.PublicOrigin + "/signin-oidc", query["redirect_uri"]);
        Assert.Contains("openid", query["scope"].ToString(), StringComparison.Ordinal);
        Assert.True(query.ContainsKey("state") && query.ContainsKey("nonce"));
    }

    [Fact]
    public async Task The_session_cookie_is_host_only_secure_and_hidden_from_scripts()
    {
        var browser = new Browser(Api);

        var landed = await browser.SignInAsync(_subject, returnUrl: "/cases?open=1");

        Assert.Equal("/cases?open=1", landed);
        var cookie = browser.ReceivedCookies.Single(c => c.StartsWith("__Host-session=", StringComparison.Ordinal))
            .ToLowerInvariant().Split("; ");
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Contains("path=/", cookie);
        Assert.DoesNotContain(cookie, part => part.StartsWith("domain=", StringComparison.Ordinal));
        Assert.DoesNotContain(cookie, part => part.StartsWith("expires=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    [InlineData("evil")]
    public async Task Sign_in_never_sends_the_browser_to_another_site(string returnUrl)
    {
        var landed = await new Browser(Api).SignInAsync(_subject, returnUrl: returnUrl);

        Assert.Equal("/", landed);
    }

    [Fact]
    public async Task The_session_says_who_is_signed_in()
    {
        var browser = new Browser(Api);
        await browser.SignInAsync(_subject, "analyst");

        var session = await browser.SessionAsync();

        Assert.Equal(_subject, session.GetProperty("subject").GetString());
        Assert.Equal(["analyst"], session.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.NotEmpty(browser.AntiforgeryToken);
    }

    [Fact]
    public async Task The_database_holds_neither_the_cookie_nor_a_readable_ticket()
    {
        var browser = await SignedInAsync();

        var row = Assert.Single(await Api.Database.QueryAsync($"SELECT encode(id, 'hex') || ' ' || encode(ticket, 'escape') {Sessions}"));

        Assert.DoesNotContain(browser.Cookies["__Host-session"], row, StringComparison.Ordinal);
        Assert.DoesNotContain(_subject, row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_signed_in_user_is_a_principal_apart_from_a_machine_client()
    {
        var browser = await SignedInAsync();

        using var created = await browser.PostAsync("/api/v1/entities", Ada, "k1");
        using var byToken = await Api.CreateEntityAsync(
            shared.Identity.Token(_subject, ["ingest"]), "k1", Ada, cancellationToken: Cancel);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (created.StatusCode, byToken.StatusCode));
        Assert.NotEqual(await created.Content.ReadAsStringAsync(Cancel), await byToken.Content.ReadAsStringAsync(Cancel));
        Assert.Single(await EntitiesAsync("session"));
        Assert.Single(await EntitiesAsync("bearer"));
    }

    // A browser that already holds a session, its owner's or one planted in it, must not carry it into the next.
    [Fact]
    public async Task Signing_in_again_ends_the_session_the_browser_had()
    {
        var browser = await SignedInAsync();
        var before = browser.Cookies["__Host-session"];
        var next = Guid.NewGuid().ToString();

        await browser.SignInAsync(next, "analyst");

        Assert.Equal(next, (await browser.SessionAsync()).GetProperty("subject").GetString());
        Assert.Empty(await Api.Database.QueryAsync($"SELECT 1 {Sessions}"));
        Assert.Single(await Api.Database.QueryAsync($"SELECT 1 FROM sessions WHERE subject = '{next}'"));
        using var replay = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
        replay.Headers.Add("Cookie", $"__Host-session={before}");
        using var refused = await Api.Client.SendAsync(replay, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Theory]
    [InlineData("no token")]
    [InlineData("made-up token")]
    [InlineData("another session's token")]
    [InlineData("foreign origin")]
    [InlineData("no origin")]
    public async Task A_forged_request_is_refused_and_changes_nothing(string forgery)
    {
        var browser = await SignedInAsync();
        var other = await SignedInAsync();

        using var response = await browser.PostAsync(
            "/api/v1/entities", Ada, "k1",
            token: forgery switch
            {
                "no token" => null,
                "made-up token" => "CfDJ8AAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                "another session's token" => other.AntiforgeryToken,
                _ => "own",
            },
            origin: forgery switch
            {
                "foreign origin" => "https://evil.example",
                "no origin" => null,
                _ => SignIn.PublicOrigin,
            });

        await Api.ProblemAsync(response, 403, Cancel);
        Assert.Empty(await EntitiesAsync());
    }

    // Same user, same browser and so the same antiforgery cookie: only the tie to the session tells the two apart.
    [Fact]
    public async Task A_token_does_not_outlive_its_session()
    {
        var browser = await SignedInAsync();
        var earlier = browser.AntiforgeryToken;
        await browser.SignInAsync(_subject);

        using var stale = await browser.PostAsync("/api/v1/entities", Ada, "k1", token: earlier);
        await browser.SessionAsync();
        using var current = await browser.PostAsync("/api/v1/entities", Ada, "k1");

        await Api.ProblemAsync(stale, 403, Cancel);
        Assert.Equal(HttpStatusCode.Created, current.StatusCode);
    }

    [Fact]
    public async Task The_role_is_needed_however_one_signs_in()
    {
        var browser = await SignedInAsync("analyst");

        using var response = await browser.PostAsync("/api/v1/entities", Ada, "k1");

        await Api.ProblemAsync(response, 403, Cancel);
        Assert.Empty(await EntitiesAsync());
    }

    [Fact]
    public async Task With_an_Authorization_header_the_cookie_counts_for_nothing()
    {
        var browser = await SignedInAsync();
        using var request = Api.Request(HttpMethod.Get, "/api/v1/graph/status", "not-a-token");

        using var response = await browser.SendAsync(request);

        await Api.ProblemAsync(response, 401, Cancel);
    }

    [Theory]
    [InlineData("29 minutes", HttpStatusCode.OK)]
    [InlineData("31 minutes", HttpStatusCode.Unauthorized)]
    public async Task An_idle_session_ends_after_half_an_hour(string idle, HttpStatusCode expected)
    {
        var browser = await SignedInAsync();
        await PostgresFixture.ExecuteAsync(Api.Database.Superuser,
            $"UPDATE sessions SET last_seen_at = now() - interval '{idle}' WHERE subject = '{_subject}'");

        using var response = await browser.GetAsync("/api/v1/session");

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.OK ? 1 : 0, (await Api.Database.QueryAsync($"SELECT 1 {Sessions}")).Count);
    }

    [Fact]
    public async Task Activity_does_not_extend_a_session_past_its_lifetime()
    {
        var browser = await SignedInAsync();
        Assert.Equal(["08:00:00"], await Api.Database.QueryAsync($"SELECT (expires_at - created_at)::text {Sessions}"));
        await PostgresFixture.ExecuteAsync(Api.Database.Superuser, $"""
            UPDATE sessions SET created_at = now() - interval '9 hours', expires_at = now() - interval '1 hour',
              last_seen_at = now() WHERE subject = '{_subject}'
            """);

        using var response = await browser.GetAsync("/api/v1/session");

        await Api.ProblemAsync(response, 401, Cancel);
        Assert.Empty(await Api.Database.QueryAsync($"SELECT 1 {Sessions}"));
    }

    [Fact]
    public async Task Sign_out_ends_the_session_on_the_server_and_at_the_provider()
    {
        var browser = await SignedInAsync();
        var copied = browser.Cookies["__Host-session"];

        using var response = await browser.PostAsync("/auth/logout");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var logout = new Uri(JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel))
            .RootElement.GetProperty("logoutUrl").GetString()!);
        var query = QueryHelpers.ParseQuery(logout.Query);
        Assert.StartsWith(shared.Identity.Issuer + "/logout", logout.AbsoluteUri, StringComparison.Ordinal);
        Assert.NotEmpty(query["id_token_hint"].ToString());
        Assert.Equal(SignIn.PublicOrigin + "/", query["post_logout_redirect_uri"]);
        Assert.Empty(await Api.Database.QueryAsync($"SELECT 1 {Sessions}"));

        // A copy of the cookie taken before signing out is worth nothing afterwards.
        using var replay = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
        replay.Headers.Add("Cookie", $"__Host-session={copied}");
        using var refused = await Api.Client.SendAsync(replay, Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Sign_out_cannot_be_forged()
    {
        var browser = await SignedInAsync();

        using var response = await browser.PostAsync("/auth/logout", token: null);

        await Api.ProblemAsync(response, 403, Cancel);
        await browser.SessionAsync();
    }

    [Fact]
    public async Task A_made_up_callback_is_refused_without_a_server_error()
    {
        using var response = await new Browser(Api).GetAsync("/signin-oidc?code=x&state=y");

        await Api.ProblemAsync(response, 400, Cancel);
    }

    private static string Nowhere => $"http://127.0.0.1:{TestEnvironment.FreePort()}/.well-known/openid-configuration";

    [Fact]
    public async Task Signing_out_does_not_depend_on_the_identity_provider()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity, cancellationToken: Cancel);
        var browser = new Browser(api);
        await browser.SignInAsync(_subject);
        await api.RestartAsync(new Dictionary<string, string> { ["TG_OIDC_METADATA_URL"] = Nowhere }, cancellationToken: Cancel);
        await browser.SessionAsync();

        using var response = await browser.PostAsync("/auth/logout");

        var text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}\n{api.Output}");
        Assert.Equal("""{"logoutUrl":null}""", text);
        Assert.Empty(await api.Database.QueryAsync($"SELECT 1 {Sessions}"));
        Assert.DoesNotContain("__Host-session", browser.Cookies.Keys);
    }

    [Fact]
    public async Task Signing_in_without_the_identity_provider_is_unavailable()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity,
            new Dictionary<string, string> { ["TG_OIDC_METADATA_URL"] = Nowhere }, cancellationToken: Cancel);

        using var response = await new Browser(api).GetAsync("/auth/login");

        await Api.ProblemAsync(response, 503, Cancel);
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [Fact]
    public async Task With_the_database_gone_a_session_is_unavailable_not_signed_out()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity, cancellationToken: Cancel);
        var database = new NpgsqlConnectionStringBuilder(api.Setting("TG_DATABASE"));
        using var link = new Link(database.Host!, database.Port);
        (database.Host, database.Port, database.Timeout) = ("127.0.0.1", link.Port, 2);
        await api.RestartAsync(new Dictionary<string, string> { ["TG_DATABASE"] = database.ConnectionString }, Cancel);
        var browser = new Browser(api);
        await browser.SignInAsync(_subject);
        await browser.SessionAsync();
        var arriving = new Browser(api);
        var callback = await arriving.ApproveAsync(_subject);

        link.Cut();
        using var session = await browser.GetAsync("/api/v1/session");
        using var signOut = await browser.PostAsync("/auth/logout");
        using var signIn = await arriving.GetAsync(callback.PathAndQuery);

        await Api.ProblemAsync(session, 503, Cancel);
        await Api.ProblemAsync(signOut, 503, Cancel);
        await Api.ProblemAsync(signIn, 503, Cancel);
    }

    // The sign-in handler answers this address itself, so it needs the limit put in front of it.
    [Fact]
    public async Task The_sign_in_callback_is_rate_limited_too()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity,
            new Dictionary<string, string> { ["TG_RATE_LIMIT_PER_MINUTE"] = "3" }, cancellationToken: Cancel);
        var statuses = new List<int>();

        for (var i = 0; i < 4; i++)
        {
            using var response = await new Browser(api).GetAsync("/signin-oidc?code=x&state=y");
            statuses.Add((int)response.StatusCode);
        }

        Assert.Equal([400, 400, 400, 429], statuses);
    }

    // Looking up a session costs a read and a write, so a flood has to be stopped before that. With the database
    // gone, a request that still reaches it answers 503.
    [Fact]
    public async Task A_flood_from_one_address_is_refused_before_the_database_is_asked()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity, cancellationToken: Cancel);
        var database = new NpgsqlConnectionStringBuilder(api.Setting("TG_DATABASE"));
        using var link = new Link(database.Host!, database.Port);
        (database.Host, database.Port, database.Timeout) = ("127.0.0.1", link.Port, 2);
        await api.RestartAsync(new Dictionary<string, string>
        {
            ["TG_DATABASE"] = database.ConnectionString,
            ["TG_RATE_LIMIT_PER_MINUTE"] = "3",
        }, Cancel);
        var browser = new Browser(api);
        await browser.SignInAsync(_subject);
        for (var i = 0; i < 30; i++)
        {
            using var sent = await browser.GetAsync("/api/v1/session");
        }

        link.Cut();
        using var refused = await browser.GetAsync("/api/v1/session");

        await Api.ProblemAsync(refused, 429, Cancel);
        Assert.NotNull(refused.Headers.RetryAfter);
    }

    // The two health checks are not limited, so they must not look at a cookie, and no other path shares the exemption.
    [Fact]
    public async Task A_health_check_never_looks_a_session_up()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity, cancellationToken: Cancel);
        var database = new NpgsqlConnectionStringBuilder(api.Setting("TG_DATABASE"));
        using var link = new Link(database.Host!, database.Port);
        (database.Host, database.Port, database.Timeout) = ("127.0.0.1", link.Port, 2);
        await api.RestartAsync(new Dictionary<string, string>
        {
            ["TG_DATABASE"] = database.ConnectionString,
            ["TG_RATE_LIMIT_PER_MINUTE"] = "3",
        }, Cancel);
        var browser = new Browser(api);
        await browser.SignInAsync(_subject);
        for (var i = 0; i < 30; i++)
        {
            using var sent = await browser.GetAsync("/api/v1/session");
        }

        link.Cut();
        using var live = await browser.GetAsync("/health/live");
        using var other = await browser.GetAsync("/health/anything");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.TooManyRequests), (live.StatusCode, other.StatusCode));
    }

    [Fact]
    public async Task Sessions_survive_a_restart_but_not_the_loss_of_the_certificate()
    {
        await using var api = await Api.StartAsync(postgres, shared.Identity, cancellationToken: Cancel);
        var browser = new Browser(api);
        await browser.SignInAsync(_subject);

        // The key ring in the database is encrypted: a dump of it alone opens nothing.
        var keys = await api.Database.QueryAsync("SELECT xml FROM data_protection_keys");
        Assert.NotEmpty(keys);
        Assert.All(keys, xml =>
        {
            Assert.Contains("encryptedSecret", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
        });

        await api.RestartAsync(cancellationToken: Cancel);
        await browser.SessionAsync();

        using var secrets = new SecretFiles();
        var other = SignIn.Settings(secrets);
        await api.RestartAsync(new Dictionary<string, string>
        {
            ["TG_DATA_PROTECTION_CERTIFICATE_FILE"] = other["TG_DATA_PROTECTION_CERTIFICATE_FILE"],
            ["TG_DATA_PROTECTION_PASSWORD_FILE"] = other["TG_DATA_PROTECTION_PASSWORD_FILE"],
        }, Cancel);
        using var response = await browser.GetAsync("/api/v1/session");

        await Api.ProblemAsync(response, 401, Cancel);

        // The old keys are lost, not the service: signing in works with the new certificate.
        await browser.SignInAsync(_subject);
        await browser.SessionAsync();
    }
}

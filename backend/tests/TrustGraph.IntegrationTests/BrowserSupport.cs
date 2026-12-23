using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;

namespace TrustGraph.IntegrationTests;

/// <summary>The sign-in half of the test identity provider: the code flow with PKCE, checked as a real one checks it.</summary>
internal static class SignIn
{
    public const string ClientId = "trustgraph-web";
    public const string ClientSecret = "test-only-client-secret";
    public const string PublicOrigin = "https://app.example.test";

    private sealed record Grant(string Subject, string[] Roles, string Nonce, string Challenge, string RedirectUri);

    public static void Map(WebApplication app, FakeIdentityProvider provider)
    {
        var grants = new ConcurrentDictionary<string, Grant>();

        // The test adds test_user and test_roles to the address the API built, in place of a sign-in form.
        app.MapGet("/realms/test/authorize", (HttpRequest request) =>
        {
            var query = request.Query;
            if (query["client_id"] != ClientId || query["response_type"] != "code" || query["code_challenge_method"] != "S256")
            {
                return Results.BadRequest("Not a code request with PKCE from the known client.");
            }

            var code = Guid.NewGuid().ToString("N");
            grants[code] = new Grant(
                query["test_user"]!, query["test_roles"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries),
                query["nonce"]!, query["code_challenge"]!, query["redirect_uri"]!);
            return Results.Redirect(QueryHelpers.AddQueryString(
                query["redirect_uri"]!, new Dictionary<string, string?> { ["code"] = code, ["state"] = query["state"] }));
        });

        app.MapPost("/realms/test/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            if (form["client_id"] != ClientId || form["client_secret"] != ClientSecret
                || !grants.TryRemove(form["code"].ToString(), out var grant)
                || form["redirect_uri"] != grant.RedirectUri
                || Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) != grant.Challenge)
            {
                return Results.BadRequest(new { error = "invalid_grant" });
            }

            var identity = provider.Token(grant.Subject, grant.Roles, token =>
            {
                token.Audience = ClientId;
                token.Claims["nonce"] = grant.Nonce;
            });
            return Results.Json(new { access_token = "unused", token_type = "Bearer", expires_in = 300, id_token = identity });
        });
    }

    /// <summary>The settings a deployment gives the API for browser sign-in, with a certificate of its own.</summary>
    public static Dictionary<string, string> Settings(SecretFiles secrets)
    {
        var password = TestEnvironment.Token();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=trustgraph-test-data-protection", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return new Dictionary<string, string>
        {
            ["TG_PUBLIC_ORIGIN"] = PublicOrigin,
            ["TG_OIDC_CLIENT_ID"] = ClientId,
            ["TG_OIDC_CLIENT_SECRET_FILE"] = secrets.Write($"client-{Guid.NewGuid():N}", ClientSecret),
            ["TG_DATA_PROTECTION_CERTIFICATE_FILE"] = secrets.WriteBytes(
                $"certificate-{Guid.NewGuid():N}.pfx", certificate.Export(X509ContentType.Pkcs12, password)),
            ["TG_DATA_PROTECTION_PASSWORD_FILE"] = secrets.Write($"certificate-password-{Guid.NewGuid():N}", password),
        };
    }
}

/// <summary>
/// As much of a browser as these tests need: it keeps cookies and follows nothing by itself. It is written here
/// because the cookies are Secure and the API is reached over http, as it is behind a TLS proxy.
/// </summary>
internal sealed class Browser(Api api)
{
    private readonly Dictionary<string, string> _cookies = [];

    public List<string> ReceivedCookies { get; } = [];

    public IReadOnlyDictionary<string, string> Cookies => _cookies;

    public string AntiforgeryToken { get; private set; } = "";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await api.Client.SendAsync(request, Cancel);
        if (response.Headers.TryGetValues("Set-Cookie", out var lines))
        {
            foreach (var line in lines)
            {
                ReceivedCookies.Add(line);
                var pair = line.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0 || line.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
                {
                    _cookies.Remove(pair[0]);
                }
                else
                {
                    _cookies[pair[0]] = pair[1];
                }
            }
        }

        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    /// <summary>Starts sign-in and returns the address the browser is sent to at the identity provider.</summary>
    public async Task<Uri> StartSignInAsync(string returnUrl = "/")
    {
        using var challenge = await GetAsync("/auth/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.True(challenge.StatusCode == HttpStatusCode.Redirect, $"{(int)challenge.StatusCode}\n{api.Output}");
        return challenge.Headers.Location!;
    }

    /// <summary>Signs in at the provider and returns where it sends the browser back to, without going there.</summary>
    public async Task<Uri> ApproveAsync(string subject, string roles = "ingest analyst", string returnUrl = "/")
    {
        var authorize = await StartSignInAsync(returnUrl);
        using var provider = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var approved = await provider.GetAsync(
            new Uri($"{authorize.AbsoluteUri}&test_user={Uri.EscapeDataString(subject)}&test_roles={Uri.EscapeDataString(roles)}"),
            Cancel);
        Assert.True(approved.StatusCode == HttpStatusCode.Redirect, await approved.Content.ReadAsStringAsync(Cancel));
        var callback = approved.Headers.Location!;
        Assert.Equal(SignIn.PublicOrigin, callback.GetLeftPart(UriPartial.Authority));
        return callback;
    }

    /// <summary>The whole code flow. Returns where the browser ends up.</summary>
    public async Task<string> SignInAsync(string subject, string roles = "ingest analyst", string returnUrl = "/")
    {
        var callback = await ApproveAsync(subject, roles, returnUrl);

        using var signedIn = await GetAsync(callback.PathAndQuery);
        Assert.True(signedIn.StatusCode == HttpStatusCode.Redirect, $"{(int)signedIn.StatusCode}\n{api.Output}");
        return signedIn.Headers.Location!.OriginalString;
    }

    /// <summary>Reads the current session and keeps its antiforgery token.</summary>
    public async Task<JsonElement> SessionAsync()
    {
        using var response = await GetAsync("/api/v1/session");
        var text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}\n{api.Output}");
        var session = JsonDocument.Parse(text).RootElement;
        AntiforgeryToken = session.GetProperty("antiforgeryToken").GetString()!;
        return session;
    }

    /// <summary>A POST as the application's own page would send it, unless a header is replaced or left out.</summary>
    public Task<HttpResponseMessage> PostAsync(
        string path, string? body = null, string? key = null, string? token = "own", string? origin = SignIn.PublicOrigin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null)
        {
            request.Headers.Add("X-CSRF-Token", token == "own" ? AntiforgeryToken : token);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return SendAsync(request);
    }
}

/// <summary>A TCP forwarder that can be cut, so that a test can take a running service's database away.</summary>
internal sealed class Link : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cut = new();

    public Link(string host, int port)
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync(host, port);
    }

    public int Port { get; }

    private int _accepted;

    /// <summary>How many connections have been made through this link.</summary>
    public int Accepted => Volatile.Read(ref _accepted);

    public void Cut()
    {
        _cut.Cancel();
        _listener.Stop();
    }

    public void Dispose()
    {
        Cut();
        _cut.Dispose();
    }

    private async Task AcceptAsync(string host, int port)
    {
        var cut = _cut.Token;
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(cut);
                Interlocked.Increment(ref _accepted);
                _ = ForwardAsync(client, host, port, cut);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Cut: nothing more is accepted.
        }
    }

    private static async Task ForwardAsync(TcpClient client, string host, int port, CancellationToken cut)
    {
        using (client)
        using (var server = new TcpClient())
        {
            try
            {
                await server.ConnectAsync(host, port, cut);
                await Task.WhenAny(
                    client.GetStream().CopyToAsync(server.GetStream(), cut),
                    server.GetStream().CopyToAsync(client.GetStream(), cut));
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or IOException)
            {
                // Either end went away; closing both is the point.
            }
        }
    }
}

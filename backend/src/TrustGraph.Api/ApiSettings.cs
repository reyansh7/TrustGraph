using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using TrustGraph.Infrastructure;

namespace TrustGraph.Api;

/// <summary>Everything the API is configured with, read and checked before it listens.</summary>
internal sealed record ApiSettings(
    string DatabaseConnection,
    string ServiceToken,
    Uri GraphAddress,
    TimeSpan GraphDeadline,
    string Issuer,
    string Audience,
    string MetadataUrl,
    bool AllowHttp,
    string RolesClaim,
    int Port,
    int RateLimitPerMinute,
    int MaxBodyBytes,
    Uri PublicOrigin,
    string ClientId,
    X509Certificate2 Certificate,
    TimeSpan SessionIdle,
    TimeSpan SessionLifetime,
    IPNetwork? ProxyNetwork,
    string ClientSecret)
{
    public static ApiSettings Read(Func<string, string?> read)
    {
        var allowHttp = read("TG_OIDC_ALLOW_HTTP") switch
        {
            null or "" or "false" => false,
            "true" => true,
            _ => throw new ConfigurationException("TG_OIDC_ALLOW_HTTP must be true or false."),
        };
        var issuer = Settings.Required(read, "TG_OIDC_ISSUER");
        WebAddress("TG_OIDC_ISSUER", issuer);
        var metadata = read("TG_OIDC_METADATA_URL") is { Length: > 0 } url
            ? url
            : issuer.TrimEnd('/') + "/.well-known/openid-configuration";
        if (WebAddress("TG_OIDC_METADATA_URL", metadata).Scheme != Uri.UriSchemeHttps && !allowHttp)
        {
            // The keys that prove every token come from here.
            throw new ConfigurationException(
                "The identity provider's keys would be fetched over http. Use https, or set TG_OIDC_ALLOW_HTTP=true "
                + "on a private network.");
        }

        var graph = WebAddress("GRAPH_GRPC_ADDRESS", Settings.Required(read, "GRAPH_GRPC_ADDRESS"));

        // The address browsers use, which is the proxy's: sign-in returns there and forged requests are told by it.
        var origin = WebAddress("TG_PUBLIC_ORIGIN", Settings.Required(read, "TG_PUBLIC_ORIGIN"));
        if (origin.Scheme != Uri.UriSchemeHttps || origin.PathAndQuery != "/" || origin.UserInfo.Length > 0)
        {
            throw new ConfigurationException("TG_PUBLIC_ORIGIN must be an https address without a path.");
        }

        return new ApiSettings(
            Settings.DatabaseConnection(read),
            Settings.Secret(read, "TG_SERVICE_TOKEN"),
            graph,
            TimeSpan.FromSeconds(Number(read, "TG_GRAPH_DEADLINE_SECONDS", 5, 60)),
            issuer,
            Settings.Required(read, "TG_OIDC_AUDIENCE"),
            metadata,
            allowHttp,
            read("TG_OIDC_ROLES_CLAIM") is { Length: > 0 } claim ? claim : "roles",
            Number(read, "TG_HTTP_PORT", 8080, 65535),
            Number(read, "TG_RATE_LIMIT_PER_MINUTE", 600, 1_000_000),
            Number(read, "TG_MAX_BODY_BYTES", 64 * 1024, 16 * 1024 * 1024),
            origin,
            Settings.Required(read, "TG_OIDC_CLIENT_ID"),
            LoadCertificate(read),
            TimeSpan.FromMinutes(Number(read, "TG_SESSION_IDLE_MINUTES", 30, 24 * 60)),
            TimeSpan.FromHours(Number(read, "TG_SESSION_LIFETIME_HOURS", 8, 24 * 7)),
            Network(read, "TG_TRUSTED_PROXY_NETWORK"),
            Settings.Secret(read, "TG_OIDC_CLIENT_SECRET"));
    }

    // Where the reverse proxy is. Only from there is X-Forwarded-For believed.
    private static IPNetwork? Network(Func<string, string?> read, string name)
    {
        var value = read(name);
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Contains('/', StringComparison.Ordinal) && IPNetwork.TryParse(value, out var network)
            ? network
            : throw new ConfigurationException($"{name} must be a network such as 10.0.0.0/24.");
    }

    // Encrypts the Data Protection keys in the database.
    private static X509Certificate2 LoadCertificate(Func<string, string?> read)
    {
        const string name = "TG_DATA_PROTECTION_CERTIFICATE_FILE";
        var path = Settings.Required(read, name);
        var password = Settings.Secret(read, "TG_DATA_PROTECTION_PASSWORD");
        try
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password);
            return certificate.HasPrivateKey
                ? certificate
                : throw new ConfigurationException($"{name}: the certificate has no private key.");
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException($"{name}: the file is not a PKCS#12 file that the password opens.", error);
        }
    }

    private static Uri WebAddress(string name, string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : throw new ConfigurationException($"{name} must be a full http or https address.");

    private static int Number(Func<string, string?> read, string name, int fallback, int largest)
    {
        var value = read(name);
        if (string.IsNullOrEmpty(value))
        {
            return fallback;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && number <= largest
            ? number
            : throw new ConfigurationException($"{name} must be a whole number from 1 to {largest}.");
    }
}

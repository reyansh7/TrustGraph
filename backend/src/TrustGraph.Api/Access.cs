using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace TrustGraph.Api;

/// <summary>
/// Who may call: a signed token from the configured issuer, or a browser session started with one, and the role
/// each operation names.
/// </summary>
internal static class Access
{
    public const string Ingest = "ingest";
    public const string Analyst = "analyst";
    public const string SignedIn = "signed-in";

    private const string Scheme = "trustgraph";

    // One rule, used everywhere: a request that carries an Authorization header is judged by that header alone.
    public static bool UsesBearer(HttpContext context) => context.Request.Headers.ContainsKey(HeaderNames.Authorization);

    public static void AddAccess(this IServiceCollection services, ApiSettings settings)
    {
        var authentication = services.AddAuthentication(Scheme);
        authentication.AddPolicyScheme(Scheme, null, choice => choice.ForwardDefaultSelector = context =>
            UsesBearer(context) ? JwtBearerDefaults.AuthenticationScheme : CookieAuthenticationDefaults.AuthenticationScheme);
        authentication.AddJwtBearer(options =>
        {
            options.MetadataAddress = settings.MetadataUrl;
            options.RequireHttpsMetadata = !settings.AllowHttp;
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false; // why a token was refused is for the log, not for its sender

            Trust(options.TokenValidationParameters, settings);
            options.TokenValidationParameters.ValidAudience = settings.Audience;

            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    // Idempotency keys and provenance are recorded per subject, so there must be one.
                    if (string.IsNullOrEmpty(context.Principal?.FindFirst("sub")?.Value))
                    {
                        context.Fail("The token names no subject.");
                    }

                    return Task.CompletedTask;
                },
            };
        });

        authentication.AddBrowserSignIn(settings);

        services.AddAuthorizationBuilder()
            // Anything that does not say otherwise needs a valid token.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Ingest, policy => policy.RequireRole(Ingest))
            .AddPolicy(Analyst, policy => policy.RequireRole(Analyst))
            .AddPolicy(SignedIn, policy => policy.RequireAuthenticatedUser()
                .RequireAssertion(context => context.Resource is HttpContext http && !UsesBearer(http)));
    }

    /// <summary>What makes a token trustworthy, the same for access tokens and for the ID token of a sign-in.</summary>
    public static void Trust(TokenValidationParameters validation, ApiSettings settings)
    {
        // Without this the issuer named by the discovery document would be trusted as well.
        validation.IssuerValidator = (issuer, _, _) => string.Equals(issuer, settings.Issuer, StringComparison.Ordinal)
            ? issuer
            : throw new SecurityTokenInvalidIssuerException("The issuer is not trusted.");
        validation.ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];
        validation.RequireSignedTokens = true;
        validation.RequireExpirationTime = true;
        validation.ClockSkew = TimeSpan.FromSeconds(30);
        validation.NameClaimType = "sub";
        validation.RoleClaimType = settings.RolesClaim;
    }

    /// <summary>
    /// The name under which idempotency keys and records are kept (ADR 0035, decision 3). A JSON array, so that
    /// no choice of issuer and subject can spell another principal's name.
    /// </summary>
    public static string PrincipalOf(HttpContext context) => JsonSerializer.Serialize(new[]
    {
        UsesBearer(context) ? "bearer" : "session",
        context.User.FindFirstValue("iss"),
        context.User.FindFirstValue("sub"),
    });
}

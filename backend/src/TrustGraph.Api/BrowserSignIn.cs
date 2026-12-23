using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TrustGraph.Infrastructure;

namespace TrustGraph.Api;

/// <summary>
/// The browser's side of access: the authorisation code flow with PKCE, a session cookie, and the two checks
/// that stop another site from using that cookie (the Origin header and an antiforgery token).
/// </summary>
internal static partial class BrowserSignIn
{
    public const string CsrfHeader = "X-CSRF-Token";
    public const string CallbackPath = "/signin-oidc";
    private const string SessionClaim = "tg:session";

    public static AuthenticationBuilder AddBrowserSignIn(this AuthenticationBuilder authentication, ApiSettings settings)
    {
        var services = authentication.Services;
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<SessionStore>();

        // The keys behind cookies and tokens, shared through the database and encrypted with the certificate:
        // a copy of the database alone opens nothing.
        services.AddDataProtection()
            .SetApplicationName("TrustGraph")
            .PersistKeysToDbContext<TrustGraphDbContext>()
            .ProtectKeysWithCertificate(settings.Certificate)
            .UnprotectKeysWithAnyCertificate(settings.Certificate);

        services.AddAntiforgery(antiforgery =>
        {
            antiforgery.HeaderName = CsrfHeader;
            Harden(antiforgery.Cookie, "__Host-antiforgery", SameSiteMode.Strict);
        });
        services.AddSingleton<IAntiforgeryAdditionalDataProvider, BoundToSession>();

        authentication.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, cookie =>
        {
            Harden(cookie.Cookie, "__Host-session", SameSiteMode.Lax);
            cookie.ExpireTimeSpan = settings.SessionLifetime;
            cookie.SlidingExpiration = false;
            cookie.Events = new CookieAuthenticationEvents
            {
                // The API answers; it never sends a caller of /api to a sign-in page.
                OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    return Task.CompletedTask;
                },
                OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                },
                OnSigningIn = context =>
                {
                    var identity = (ClaimsIdentity)context.Principal!.Identity!;
                    identity.AddClaim(new Claim(SessionClaim, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16))));
                    return Task.CompletedTask;
                },
            };
        });
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<SessionStore>((cookie, store) => cookie.SessionStore = store);

        return authentication.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidc =>
        {
            oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            oidc.MetadataAddress = settings.MetadataUrl;
            oidc.RequireHttpsMetadata = !settings.AllowHttp;
            oidc.ClientId = settings.ClientId;
            oidc.ClientSecret = settings.ClientSecret;
            oidc.ResponseType = OpenIdConnectResponseType.Code;
            // The code comes back in the address, a top-level GET, so the cookies of the flow can stay SameSite=Lax.
            oidc.ResponseMode = OpenIdConnectResponseMode.Query;
            oidc.UsePkce = true;
            oidc.CallbackPath = CallbackPath;
            oidc.MapInboundClaims = false;
            oidc.ClaimActions.Remove("iss"); // part of the principal's name
            oidc.SaveTokens = false; // nothing but the ID token is kept, and that only for signing out
            Harden(oidc.CorrelationCookie, oidc.CorrelationCookie.Name!, SameSiteMode.Lax);
            Harden(oidc.NonceCookie, oidc.NonceCookie.Name!, SameSiteMode.Lax);
            Access.Trust(oidc.TokenValidationParameters, settings);
            oidc.Events = new OpenIdConnectEvents
            {
                OnTokenValidated = context =>
                {
                    if (string.IsNullOrEmpty(context.Principal?.FindFirst("sub")?.Value))
                    {
                        context.Fail("The token names no subject.");
                    }
                    else
                    {
                        context.Properties!.StoreTokens(
                            [new AuthenticationToken { Name = "id_token", Value = context.TokenEndpointResponse!.IdToken }]);
                    }

                    return Task.CompletedTask;
                },
                OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    LogSignInFailure(
                        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                            .CreateLogger("TrustGraph.Api.SignIn"),
                        context.Failure!);
                    await Problems.Result(StatusCodes.Status400BadRequest, detail: "Sign-in did not complete.")
                        .ExecuteAsync(context.HttpContext);
                },
            };
        });
    }

    /// <summary>
    /// Refuses a request that changes something on the strength of a cookie unless it came from our own pages.
    /// A request with an Authorization header is not authenticated by cookie, so it needs neither check.
    /// </summary>
    public static void UseForgeryProtection(this IApplicationBuilder app, ApiSettings settings)
    {
        var origin = settings.PublicOrigin.GetLeftPart(UriPartial.Authority);
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)
                || context.User.Identity?.IsAuthenticated != true || Access.UsesBearer(context))
            {
                await next(context);
                return;
            }

            var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
            if (context.Request.Headers.Origin != origin || !await antiforgery.IsRequestValidAsync(context))
            {
                await Problems.Result(StatusCodes.Status403Forbidden, detail: "The antiforgery check failed.")
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });
    }

    public static void MapSignIn(this IEndpointRouteBuilder routes, ApiSettings settings)
    {
        routes.MapGet("/auth/login", async (
                string? returnUrl, HttpContext context, IOptionsMonitor<OpenIdConnectOptions> options,
                CancellationToken cancellationToken) =>
                await ProviderAsync(context, options, cancellationToken) is null
                    ? Problems.Unavailable(context, "The identity provider is not available.")
                    : Results.Challenge(
                        new AuthenticationProperties { RedirectUri = OwnPage(returnUrl) },
                        [OpenIdConnectDefaults.AuthenticationScheme]))
            .AllowAnonymous();

        routes.MapGet("/api/v1/session", (HttpContext context, IAntiforgery antiforgery) =>
            {
                var user = context.User;
                return Results.Json(new
                {
                    subject = user.FindFirstValue("sub"),
                    issuer = user.FindFirstValue("iss"),
                    name = user.FindFirstValue("name") ?? user.FindFirstValue("preferred_username"),
                    roles = user.FindAll(settings.RolesClaim).Select(claim => claim.Value),
                    antiforgeryToken = antiforgery.GetAndStoreTokens(context).RequestToken,
                });
            })
            .RequireAuthorization(Access.SignedIn);

        routes.MapPost("/auth/logout", async (
                HttpContext context, IOptionsMonitor<OpenIdConnectOptions> options, CancellationToken cancellationToken) =>
            {
                var idToken = await context.GetTokenAsync(CookieAuthenticationDefaults.AuthenticationScheme, "id_token");
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

                // The page sends the browser there, so that the provider's own session ends too. The session here is
                // already over, whether or not the provider can be asked.
                var configuration = await ProviderAsync(context, options, cancellationToken);
                var logoutUrl = string.IsNullOrEmpty(configuration?.EndSessionEndpoint)
                    ? null
                    : QueryHelpers.AddQueryString(configuration.EndSessionEndpoint, new Dictionary<string, string?>
                    {
                        ["id_token_hint"] = idToken,
                        ["post_logout_redirect_uri"] = settings.PublicOrigin.AbsoluteUri,
                    });
                return Results.Json(new { logoutUrl });
            })
            .RequireAuthorization(Access.SignedIn);
    }

    // The provider's description of itself, or null when it cannot be fetched.
    private static async Task<OpenIdConnectConfiguration?> ProviderAsync(
        HttpContext context, IOptionsMonitor<OpenIdConnectOptions> options, CancellationToken cancellationToken)
    {
        try
        {
            return await options.Get(OpenIdConnectDefaults.AuthenticationScheme)
                .ConfigurationManager!.GetConfigurationAsync(cancellationToken);
        }
        catch (InvalidOperationException error)
        {
            LogProviderUnavailable(
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("TrustGraph.Api.SignIn"), error);
            return null;
        }
    }

    // Only a path on this site. "//host" and "/\host" would take the browser elsewhere.
    private static string OwnPage(string? returnUrl) =>
        returnUrl is ['/', ..] && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            && !returnUrl.Any(c => c == '\\' || char.IsControl(c))
            ? returnUrl
            : "/";

    private static void Harden(CookieBuilder cookie, string name, SameSiteMode sameSite)
    {
        cookie.Name = name;
        cookie.HttpOnly = true;
        cookie.SecurePolicy = CookieSecurePolicy.Always;
        cookie.SameSite = sameSite;
        cookie.IsEssential = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in did not complete")]
    private static partial void LogSignInFailure(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The identity provider cannot be reached")]
    private static partial void LogProviderUnavailable(ILogger logger, Exception error);

    /// <summary>Ties an antiforgery token to one session, not merely to one user.</summary>
    private sealed class BoundToSession : IAntiforgeryAdditionalDataProvider
    {
        public string GetAdditionalData(HttpContext context) => context.User.FindFirstValue(SessionClaim) ?? "";

        public bool ValidateAdditionalData(HttpContext context, string additionalData) =>
            additionalData.Length > 0 && additionalData == context.User.FindFirstValue(SessionClaim);
    }
}

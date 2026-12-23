using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TrustGraph.Api;
using TrustGraph.Infrastructure;
using BadHttpRequestException = Microsoft.AspNetCore.Http.BadHttpRequestException;

var builder = WebApplication.CreateBuilder(args);
ApiSettings settings;
try
{
    settings = ApiSettings.Read(name => builder.Configuration[name]);
}
catch (ConfigurationException error)
{
    Console.Error.WriteLine($"The API cannot start: {error.Message}");
    return 1;
}

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Logging.AddFilter("Grpc", LogLevel.Warning);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.ListenAnyIP(settings.Port, listen => listen.Protocols = HttpProtocols.Http1);
    kestrel.Limits.MaxRequestBodySize = settings.MaxBodyBytes;
    kestrel.AddServerHeader = false;
});

builder.Services.AddSingleton(settings);
builder.Services.AddDbContext<TrustGraphDbContext>(options => options.UseNpgsql(settings.DatabaseConnection));
builder.Services.AddAccess(settings);
builder.Services.AddGraphClient(settings);
builder.Services.AddSingleton<Readiness>();
builder.Services.AddRateLimiter(limiter =>
{
    limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        // Each principal has its own allowance. Callers without a valid token share one per address.
        var partition = context.User.Identity?.IsAuthenticated == true
            ? Access.PrincipalOf(context)
            : $"anonymous {AddressOf(context)}";
        return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.RateLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });
    limiter.OnRejected = async (rejected, _) => await RefuseAsync(rejected.HttpContext, rejected.Lease);
});

// Looking up a session costs a database read and a write, so an address sending far more than any one principal may
// is stopped before its session is looked up. Ten principals' worth, since many users can share an address.
using var perAddress = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    RateLimitPartition.GetFixedWindowLimiter(AddressOf(context), _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = settings.RateLimitPerMinute * 10,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    }));

var app = builder.Build();

// The proxy ends TLS and is the only way in, so every request is for the public origin, whatever it arrived as.
app.Use((context, next) =>
{
    context.Request.Scheme = settings.PublicOrigin.Scheme;
    context.Request.Host = new HostString(settings.PublicOrigin.Authority);
    return next(context);
});

// Callers without a token are told apart by address, which behind the proxy is only in the header it writes.
if (settings.ProxyNetwork is { } proxyNetwork)
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
    forwarded.KnownProxies.Clear();
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownIPNetworks.Add(proxyNetwork);
    app.UseForwardedHeaders(forwarded);
}

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var result = error switch
    {
        BadHttpRequestException bad => Problems.Result(bad.StatusCode), // among them a body over the limit
        _ when IsDatabaseUnavailable(error) => Problems.Unavailable(context, "The database is not available."),
        _ => Problems.Result(StatusCodes.Status500InternalServerError),
    };
    await result.ExecuteAsync(context);
}));
// Refusals that the framework makes without a body, such as 401, 403, 404 and 405.
app.UseStatusCodePages(pages => Problems.Result(pages.HttpContext.Response.StatusCode).ExecuteAsync(pages.HttpContext));
app.Use(async (context, next) =>
{
    using var lease = perAddress.AttemptAcquire(context);
    await (lease.IsAcquired ? next(context) : RefuseAsync(context, lease));
});
// The sign-in handler answers its callback from inside authentication, so the limit has to come first there. Nobody
// is signed in at that point, so it counts by address.
app.UseWhen(context => context.Request.Path == BrowserSignIn.CallbackPath, callback => callback.UseRateLimiter());
app.UseAuthentication();
app.UseRateLimiter(); // before authorisation, so that refused requests count too
app.UseAuthorization();
app.UseForgeryProtection(settings);

app.MapEntities();
app.MapGraphStatus();
app.MapSignIn(settings);

// Live: the process answers. Ready: it can also reach its database. Ingestion does not need a graph worker.
// Both are answered as soon as they are matched: they are not limited, so they must not cost a session lookup.
app.MapGet("/health/live", () => Results.Ok()).AllowAnonymous().ShortCircuit();
app.MapGet("/health/ready", async (Readiness readiness, CancellationToken cancellationToken) =>
        await readiness.AskAsync().WaitAsync(cancellationToken)
            ? Results.Ok()
            : Problems.Result(StatusCodes.Status503ServiceUnavailable))
    .AllowAnonymous()
    .ShortCircuit();

await app.RunAsync();
return 0;

static async Task RefuseAsync(HttpContext context, RateLimitLease lease)
{
    var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(1);
    context.Response.Headers.RetryAfter =
        Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
    await Problems.Result(StatusCodes.Status429TooManyRequests).ExecuteAsync(context);
}

// The address a caller is counted by. One IPv6 caller commonly holds a whole /64, so the /64 is counted.
static string AddressOf(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    if (address?.IsIPv4MappedToIPv6 == true)
    {
        address = address.MapToIPv4();
    }

    if (address?.AddressFamily != AddressFamily.InterNetworkV6)
    {
        return $"{address}";
    }

    var bytes = address.GetAddressBytes();
    Array.Clear(bytes, 8, 8);
    return $"{new IPAddress(bytes)}/64";
}

// A server that cannot be reached, or says to try again. Any other database error is a fault of ours.
static bool IsDatabaseUnavailable(Exception? error)
{
    for (; error is not null; error = error.InnerException)
    {
        if (error is NpgsqlException database)
        {
            return database is not PostgresException || database.IsTransient;
        }
    }

    return false;
}

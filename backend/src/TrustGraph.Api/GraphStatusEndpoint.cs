using Grpc.Core;
using Grpc.Net.Client.Balancer;
using Grpc.Net.Client.Configuration;
using TrustGraph.Contracts.V1;
using TrustGraph.Infrastructure;
using Stream = TrustGraph.Contracts.V1.Stream;

namespace TrustGraph.Api;

/// <summary>GET /api/v1/graph/status, answered by whichever graph worker can (ADR 0010).</summary>
internal static partial class GraphStatusEndpoint
{
    private static readonly (Stream Stream, string Id)[] Streams =
        [(Stream.Ledger, "ledger"), (Stream.Reference, "reference"), (Stream.Chain1, "chain:1")];

    public static void AddGraphClient(this IServiceCollection services, ApiSettings settings)
    {
        var address = settings.GraphAddress;
        // Without an interval the name is looked up again only when a connection breaks, so a worker added beside
        // healthy or merely failing ones would never be used.
        services.AddSingleton<ResolverFactory>(_ => new DnsResolverFactory(refreshInterval: TimeSpan.FromSeconds(10)));
        // dns:/// makes the client resolve the name itself and spread calls over every address behind it.
        services.AddGrpcClient<GraphQuery.GraphQueryClient>(client =>
                client.Address = new Uri($"dns:///{address.Host}:{address.Port}"))
            .ConfigureChannel(channel =>
            {
                channel.Credentials = address.Scheme == Uri.UriSchemeHttps
                    ? ChannelCredentials.SecureSsl
                    : ChannelCredentials.Insecure;
                channel.ServiceConfig = new ServiceConfig
                {
                    LoadBalancingConfigs = { new RoundRobinConfig() },
                    MethodConfigs =
                    {
                        // Every call is a read, so it is safe to repeat. The call's deadline covers all attempts.
                        new MethodConfig
                        {
                            Names = { MethodName.Default },
                            RetryPolicy = new RetryPolicy
                            {
                                MaxAttempts = 4,
                                InitialBackoff = TimeSpan.FromMilliseconds(50),
                                MaxBackoff = TimeSpan.FromMilliseconds(500),
                                BackoffMultiplier = 2,
                                RetryableStatusCodes = { StatusCode.Unavailable },
                            },
                        },
                    },
                };
            });
    }

    public static void MapGraphStatus(this IEndpointRouteBuilder routes) =>
        routes.MapGet("/api/v1/graph/status", GetAsync).RequireAuthorization(Access.Analyst);

    private static async Task<IResult> GetAsync(
        HttpContext context, GraphQuery.GraphQueryClient graph, ApiSettings settings, ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        GetStatusResponse answer;
        try
        {
            answer = await graph.GetStatusAsync(
                new GetStatusRequest(),
                new Metadata { { "authorization", $"Bearer {settings.ServiceToken}" } },
                DateTime.UtcNow + settings.GraphDeadline,
                cancellationToken);
        }
        catch (RpcException error) when (!cancellationToken.IsCancellationRequested)
        {
            // Never an empty graph in place of an answer.
            LogFailure(loggers.CreateLogger("TrustGraph.Api.Graph"), error.StatusCode, error);
            return Problems.Unavailable(context, "The graph is not available.");
        }

        var streams = Streams
            .Select(known => (known.Id, Status: answer.Streams.Single(status => status.Stream == known.Stream)))
            .ToList();
        var watermark = streams.ToDictionary(s => s.Id, s => checked((long)s.Status.AppliedVersion));
        return Results.Json(new
        {
            ready = answer.Ready,
            watermark = new { epoch = answer.Epoch, streams = watermark },
            watermarkToken = WatermarkToken.Encode(checked((int)answer.Epoch), watermark),
            streams = streams.Select(s => new
            {
                streamId = s.Id,
                appliedVersion = s.Status.AppliedVersion,
                headVersion = s.Status.HeadVersion,
                halted = s.Status.Halted,
            }),
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No graph worker answered: {Status}")]
    private static partial void LogFailure(ILogger logger, StatusCode status, Exception error);
}

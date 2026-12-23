using System.Security.Cryptography;
using System.Text;
using Grpc.Core;
using Grpc.Core.Interceptors;
using TrustGraph.Infrastructure;

namespace TrustGraph.GraphWorker;

/// <summary>
/// The shared secret the API presents (ADR 0010). The previous value stays valid while a new one is rolled out.
/// </summary>
internal sealed class ServiceTokens
{
    private const int MinimumLength = 32;
    private const string Scheme = "Bearer ";

    private readonly byte[] _current;
    private readonly byte[]? _previous;

    public ServiceTokens(string current, string? previous)
    {
        _current = Hash(Checked(current));
        _previous = previous is null ? null : Hash(Checked(previous));
    }

    public bool Accepts(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return false;
        }

        // Hashes have one length, so the comparison takes the same time whatever was sent; both are always compared.
        var presented = Hash(authorization[Scheme.Length..]);
        var current = CryptographicOperations.FixedTimeEquals(presented, _current);
        var previous = _previous is not null && CryptographicOperations.FixedTimeEquals(presented, _previous);
        return current | previous;
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string Checked(string token) =>
        token.Length >= MinimumLength
            ? token
            : throw new ConfigurationException($"A service token must have at least {MinimumLength} characters.");
}

/// <summary>Refuses every call that does not carry the service token. There is no anonymous method.</summary>
internal sealed class ServiceTokenInterceptor(ServiceTokens tokens) : Interceptor
{
    public override Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        Require(context);
        return continuation(request, context);
    }

    public override Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream, ServerCallContext context,
        ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Require(context);
        return continuation(requestStream, context);
    }

    public override Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request, IServerStreamWriter<TResponse> responseStream, ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Require(context);
        return continuation(request, responseStream, context);
    }

    public override Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream, IServerStreamWriter<TResponse> responseStream, ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Require(context);
        return continuation(requestStream, responseStream, context);
    }

    private void Require(ServerCallContext context)
    {
        if (!tokens.Accepts(context.RequestHeaders.GetValue("authorization")))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "A service token is required."));
        }
    }
}

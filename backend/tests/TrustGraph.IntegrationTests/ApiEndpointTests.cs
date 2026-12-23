extern alias api;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace TrustGraph.IntegrationTests;

/// <summary>Deny by default, checked against the endpoints that exist rather than the ones a test remembers.</summary>
public sealed class ApiEndpointTests
{
    [Fact]
    public void Every_endpoint_says_who_may_call_it()
    {
        using var secrets = new SecretFiles();
        var settings = new Dictionary<string, string>(SignIn.Settings(secrets))
        {
            ["TG_SERVICE_TOKEN_FILE"] = secrets.Write("token", TestEnvironment.Token()),
            ["GRAPH_GRPC_ADDRESS"] = "http://localhost:1",
            ["TG_OIDC_ISSUER"] = "https://id.example.test/realms/trustgraph",
            ["TG_OIDC_AUDIENCE"] = FakeIdentityProvider.Audience,
            ["TG_DATABASE"] = "Host=127.0.0.1;Port=1;Username=x;Database=x;Timeout=1",
            ["TG_DATABASE_PASSWORD_FILE"] = secrets.Write("password", "x"),
        };
        using var factory = new WebApplicationFactory<api::Program>().WithWebHostBuilder(host =>
        {
            foreach (var (name, value) in settings)
            {
                host.UseSetting(name, value);
            }
        });

        var found = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method =>
            {
                var policies = string.Join(",", endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy));
                var rule = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null ? "anonymous" : policies;
                return $"{method} {endpoint.RoutePattern.RawText}: {rule}";
            }));

        // /signin-oidc is not listed: the sign-in handler answers it before routing reaches an endpoint.
        Assert.Equal(
            [
                "GET /api/v1/graph/status: analyst",
                "GET /api/v1/session: signed-in",
                "GET /auth/login: anonymous",
                "GET /health/live: anonymous",
                "GET /health/ready: anonymous",
                "POST /api/v1/entities: ingest",
                "POST /auth/logout: signed-in",
            ],
            found.Order(StringComparer.Ordinal));
    }
}

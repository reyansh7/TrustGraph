using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using TrustGraph.Infrastructure;

namespace TrustGraph.Api;

/// <summary>
/// POST /api/v1/entities. The order is that of docs/architecture/data-representation.md, section 7: validate,
/// claim the idempotency key, write, commit.
/// </summary>
internal static class Entities
{
    private const string Path = "/api/v1/entities";
    private const string KeyHeader = "Idempotency-Key";
    private const int Longest = 200;

    public static void MapEntities(this IEndpointRouteBuilder routes) =>
        routes.MapPost(Path, CreateAsync).RequireAuthorization(Access.Ingest);

    private static async Task<IResult> CreateAsync(
        HttpContext context, TrustGraphDbContext database, CancellationToken cancellationToken)
    {
        var keys = context.Request.Headers[KeyHeader];
        if (keys.Count != 1 || keys[0] is not { Length: > 0 } key || key.EnumerateRunes().Count() > Longest)
        {
            return Problems.Invalid(KeyHeader, $"One {KeyHeader} header of 1 to {Longest} characters is required.");
        }

        if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var type)
            || !type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || (type.Charset.HasValue && !type.Charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)))
        {
            return Problems.Invalid("Content-Type", "The body must be application/json in UTF-8.");
        }

        using var body = new MemoryStream();
        await context.Request.Body.CopyToAsync(body, cancellationToken);

        JsonDocument document;
        try
        {
            document = CanonicalJson.Parse(body.ToArray());
        }
        catch (JsonException)
        {
            return Problems.Invalid("body", "The body is not unambiguous JSON.");
        }

        using (document)
        {
            var errors = Validate(document.RootElement, out var kind, out var displayName);
            if (errors.Count > 0)
            {
                return Problems.Invalid(errors);
            }

            return await StoreAsync(
                database, Access.PrincipalOf(context), key,
                CanonicalJson.RequestHash("POST", Path, document.RootElement), kind, displayName, cancellationToken);
        }
    }

    private static List<FieldError> Validate(JsonElement body, out string kind, out string displayName)
    {
        kind = displayName = "";
        var errors = new List<FieldError>();
        if (body.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new("body", "The body must be a JSON object."));
            return errors;
        }

        // Closed, so that a misspelled field is an error and not silently ignored.
        foreach (var property in body.EnumerateObject())
        {
            if (property.Name is not ("kind" or "displayName"))
            {
                errors.Add(new(property.Name.Length <= 100 ? property.Name : property.Name[..100], "Unknown field."));
            }
        }

        if (String(body, "kind") is "person" or "organisation")
        {
            kind = String(body, "kind")!;
        }
        else
        {
            errors.Add(new("kind", "Must be person or organisation."));
        }

        // PostgreSQL text cannot hold U+0000.
        var name = String(body, "displayName");
        if (name is { Length: > 0 } && name.EnumerateRunes().Count() <= Longest && !name.Contains('\0', StringComparison.Ordinal))
        {
            displayName = name;
        }
        else
        {
            errors.Add(new("displayName", $"Must be 1 to {Longest} characters, none of them U+0000."));
        }

        return errors;
    }

    private static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<IResult> StoreAsync(
        TrustGraphDbContext database, string principal, string key, byte[] requestHash, string kind, string displayName,
        CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        var response = JsonSerializer.SerializeToUtf8Bytes(new { id });

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        // The key first. While another transaction holds the same key uncommitted, this statement waits for it,
        // so concurrent copies of a request create one entity and get one answer.
        var claimed = await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO idempotency_keys (client_id, key, request_hash, response_status, response_body)
            VALUES ({principal}, {key}, {requestHash}, {StatusCodes.Status201Created}, {response})
            ON CONFLICT (client_id, key) DO NOTHING
            """,
            cancellationToken);
        if (claimed == 0)
        {
            var stored = await database.IdempotencyKeys.AsNoTracking()
                .SingleAsync(row => row.ClientId == principal && row.Key == key, cancellationToken);
            return stored.RequestHash.AsSpan().SequenceEqual(requestHash)
                ? new StoredResponse(stored.ResponseStatus, stored.ResponseBody)
                : Problems.Result(
                    StatusCodes.Status409Conflict, "IDEMPOTENCY_KEY_REUSED",
                    "This key was already used for a different request.");
        }

        database.Entities.Add(new Entity { Id = id, Kind = kind, DisplayName = displayName, IngestedBy = principal });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoredResponse(StatusCodes.Status201Created, response);
    }

    /// <summary>The recorded bytes, unchanged: a repeated request gets exactly what the first one got.</summary>
    private sealed class StoredResponse(int status, byte[] body) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = status;
            httpContext.Response.ContentType = "application/json";
            httpContext.Response.ContentLength = body.Length;
            await httpContext.Response.Body.WriteAsync(body, httpContext.RequestAborted);
        }
    }
}

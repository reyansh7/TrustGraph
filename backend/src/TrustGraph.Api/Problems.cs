using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace TrustGraph.Api;

internal sealed record FieldError(string Field, string Message);

/// <summary>
/// Every error is an RFC 9457 problem with the trace ID. Written here, not negotiated: the framework's writer
/// sends nothing to a caller whose Accept header does not name JSON.
/// </summary>
internal static class Problems
{
    private static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static IResult Result(
        int status, string? code = null, string? detail = null, IReadOnlyList<FieldError>? errors = null) =>
        Results.Json(
            new Problem(
                "about:blank",
                ReasonPhrases.GetReasonPhrase(status),
                status,
                Activity.Current?.TraceId.ToString() ?? ActivityTraceId.CreateRandom().ToString(),
                detail,
                code,
                errors),
            Options, "application/problem+json", status);

    public static IResult Invalid(params IReadOnlyList<FieldError> errors) =>
        Result(StatusCodes.Status400BadRequest, errors: errors);

    public static IResult Invalid(string field, string message) => Invalid([new FieldError(field, message)]);

    /// <summary>Something behind the API cannot answer just now. The reason goes to the log, not to the caller.</summary>
    public static IResult Unavailable(HttpContext context, string detail)
    {
        context.Response.Headers.RetryAfter = 1.ToString(CultureInfo.InvariantCulture);
        return Result(StatusCodes.Status503ServiceUnavailable, detail: detail);
    }

    private sealed record Problem(
        string Type, string Title, int Status, string TraceId, string? Detail, string? Code,
        IReadOnlyList<FieldError>? Errors);
}

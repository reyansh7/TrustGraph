using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TrustGraph.Infrastructure;

/// <summary>
/// JSON Canonicalization Scheme, RFC 8785: the bytes that Trust Graph hashes
/// (docs/architecture/data-representation.md, section 6). Input that two readers could take differently,
/// such as a repeated key or half a surrogate pair, is refused with a <see cref="JsonException"/>.
/// </summary>
public static class CanonicalJson
{
    // Repeated keys, comments and trailing commas are all refused.
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    // Throws instead of writing a replacement character.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static JsonDocument Parse(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            var document = JsonDocument.Parse(utf8Json, Strict);
            try
            {
                // Strings are decoded only when read, so read them all now: later readers cannot fail.
                Write(new StringBuilder(), document.RootElement);
                return document;
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }
        catch (InvalidOperationException error)
        {
            throw new JsonException("The text is not valid Unicode.", error);
        }
    }

    public static byte[] Canonicalize(ReadOnlyMemory<byte> utf8Json)
    {
        using var document = Parse(utf8Json);
        return Canonicalize(document.RootElement);
    }

    public static byte[] Canonicalize(JsonElement element)
    {
        var text = new StringBuilder();
        Write(text, element);
        return Utf8.GetBytes(text.ToString());
    }

    /// <summary>SHA-256 of {"body":...,"method":...,"path":...}: what makes a retried request the same request.</summary>
    public static byte[] RequestHash(string method, string path, JsonElement body)
    {
        var text = new StringBuilder("{\"body\":");
        Write(text, body);
        text.Append(",\"method\":");
        WriteString(text, method);
        text.Append(",\"path\":");
        WriteString(text, path);
        text.Append('}');
        return SHA256.HashData(Utf8.GetBytes(text.ToString()));
    }

    private static void Write(StringBuilder text, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                var first = true;
                // Ordinal order is UTF-16 code unit order, which is what the RFC asks for.
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        text.Append(',');
                    }

                    first = false;
                    WriteString(text, property.Name);
                    text.Append(':');
                    Write(text, property.Value);
                }

                text.Append('}');
                break;

            case JsonValueKind.Array:
                text.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index++ > 0)
                    {
                        text.Append(',');
                    }

                    Write(text, item);
                }

                text.Append(']');
                break;

            case JsonValueKind.String:
                WriteString(text, element.GetString()!);
                break;

            case JsonValueKind.Number:
                WriteNumber(text, element);
                break;

            case JsonValueKind.True:
                text.Append("true");
                break;

            case JsonValueKind.False:
                text.Append("false");
                break;

            case JsonValueKind.Null:
                text.Append("null");
                break;

            default:
                throw new JsonException("The value cannot be written as JSON.");
        }
    }

    // Only the characters that JSON requires are escaped. System.Text.Json escapes more, so it is not used here.
    private static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (var character in value)
        {
            var escape = character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\b' => "\\b",
                '\t' => "\\t",
                '\n' => "\\n",
                '\f' => "\\f",
                '\r' => "\\r",
                < ' ' => "\\u" + ((int)character).ToString("x4", CultureInfo.InvariantCulture),
                _ => null,
            };

            if (escape is null)
            {
                text.Append(character);
            }
            else
            {
                text.Append(escape);
            }
        }

        text.Append('"');
    }

    // A number is an IEEE double, written as ECMAScript's Number.prototype.toString writes it (RFC 8785, 3.2.2.3).
    private static void WriteNumber(StringBuilder text, JsonElement element)
    {
        if (!element.TryGetDouble(out var value) || !double.IsFinite(value))
        {
            throw new JsonException("The number is too large.");
        }

        if (value == 0)
        {
            text.Append('0'); // also for minus zero
            return;
        }

        if (value < 0)
        {
            text.Append('-');
        }

        // "R" gives the shortest digits that read back as the same double; only the layout differs.
        var shortest = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var e = shortest.IndexOf('E', StringComparison.Ordinal);
        var mantissa = e < 0 ? shortest : shortest[..e];
        var exponent = e < 0 ? 0 : int.Parse(shortest.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        var digits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);

        // point: where the decimal point sits, counted from the first significant digit.
        var point = (dot < 0 ? mantissa.Length : dot) + exponent - (digits.Length - digits.TrimStart('0').Length);
        digits = digits.Trim('0');

        if (digits.Length <= point && point <= 21)
        {
            text.Append(digits).Append('0', point - digits.Length);
        }
        else if (point is > 0 and <= 21)
        {
            text.Append(digits, 0, point).Append('.').Append(digits, point, digits.Length - point);
        }
        else if (point is > -6 and <= 0)
        {
            text.Append("0.").Append('0', -point).Append(digits);
        }
        else
        {
            text.Append(digits[0]);
            if (digits.Length > 1)
            {
                text.Append('.').Append(digits, 1, digits.Length - 1);
            }

            var power = point - 1;
            text.Append('e').Append(power < 0 ? '-' : '+').Append(Math.Abs(power).ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>The opaque form of a watermark that the API hands to its callers.</summary>
public static class WatermarkToken
{
    public static string Encode(int epoch, IEnumerable<KeyValuePair<string, long>> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var json = JsonSerializer.SerializeToElement(new { e = epoch, s = positions.ToDictionary() });
        return Convert.ToBase64String(CanonicalJson.Canonicalize(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

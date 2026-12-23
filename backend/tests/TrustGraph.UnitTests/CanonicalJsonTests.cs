using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TrustGraph.Infrastructure;

namespace TrustGraph.UnitTests;

/// <summary>RFC 8785 canonical JSON, against the RFC's own samples and the contract vectors.</summary>
public sealed class CanonicalJsonTests
{
    private static readonly JsonElement Vectors = JsonDocument.Parse(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "vectors", "hashes.json"))).RootElement;

    private static string Canonical(string json) =>
        Encoding.UTF8.GetString(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(json)));

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    [Theory]
    [InlineData("contentHash")]
    [InlineData("requestHash")]
    public void Contract_vectors_give_their_canonical_form_and_hash(string kind)
    {
        foreach (var vector in Vectors.GetProperty(kind).EnumerateArray())
        {
            var canonical = CanonicalJson.Canonicalize(vector.GetProperty("input"));

            Assert.Equal(vector.GetProperty("canonical").GetString(), Encoding.UTF8.GetString(canonical));
            Assert.Equal(vector.GetProperty("sha256").GetString(), Hex(SHA256.HashData(canonical)));
        }
    }

    [Fact]
    public void The_request_hash_is_the_hash_of_body_method_and_path()
    {
        foreach (var vector in Vectors.GetProperty("requestHash").EnumerateArray())
        {
            var input = vector.GetProperty("input");

            var hash = CanonicalJson.RequestHash(
                input.GetProperty("method").GetString()!, input.GetProperty("path").GetString()!, input.GetProperty("body"));

            Assert.Equal(vector.GetProperty("sha256").GetString(), Hex(hash));
        }
    }

    [Fact]
    public void The_watermark_token_matches_the_contract_vector()
    {
        var vector = Vectors.GetProperty("watermarkToken");
        var positions = vector.GetProperty("positions").EnumerateObject()
            .Select(p => KeyValuePair.Create(p.Name, p.Value.GetInt64()));

        var token = WatermarkToken.Encode(vector.GetProperty("epoch").GetInt32(), positions);

        Assert.Equal(vector.GetProperty("base64url").GetString(), token);
    }

    // RFC 8785 sections 3.2.2 to 3.2.4.
    [Fact]
    public void The_sample_of_the_RFC_gives_its_printed_bytes()
    {
        const string input = """
            {
              "numbers": [333333333.33333329, 1E30, 4.50, 2e-3, 0.000000000000000000000000001],
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;
        const string expected =
            "7b226c69746572616c73223a5b6e756c6c2c747275652c66616c73655d2c226e756d62657273223a"
            + "5b3333333333333333332e333333333333332c31652b33302c342e352c302e3030322c31652d3237"
            + "5d2c22737472696e67223a22e282ac245c75303030665c6e4127425c225c5c5c5c5c222f227d";

        Assert.Equal(expected, Hex(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(input))));
    }

    // RFC 8785 section 3.2.3: keys are ordered by UTF-16 code units, not by code point.
    [Fact]
    public void Keys_are_ordered_as_the_sorting_sample_of_the_RFC()
    {
        const string input = """
            {
              "\u20ac": "Euro Sign",
              "\r": "Carriage Return",
              "\ufb33": "Hebrew Letter Dalet With Dagesh",
              "1": "One",
              "\ud83d\ude00": "Emoji: Grinning Face",
              "\u0080": "Control",
              "\u00f6": "Latin Small Letter O With Diaeresis"
            }
            """;

        using var result = JsonDocument.Parse(Canonical(input));

        Assert.Equal(
            ["Carriage Return", "One", "Control", "Latin Small Letter O With Diaeresis", "Euro Sign",
                "Emoji: Grinning Face", "Hebrew Letter Dalet With Dagesh"],
            result.RootElement.EnumerateObject().Select(p => p.Value.GetString()!));
    }

    // RFC 8785 Appendix B: IEEE 754 bits and the expected JSON number.
    [Theory]
    [InlineData(0x0000000000000000UL, "0")]
    [InlineData(0x8000000000000000UL, "0")]
    [InlineData(0x0000000000000001UL, "5e-324")]
    [InlineData(0x8000000000000001UL, "-5e-324")]
    [InlineData(0x7fefffffffffffffUL, "1.7976931348623157e+308")]
    [InlineData(0xffefffffffffffffUL, "-1.7976931348623157e+308")]
    [InlineData(0x4340000000000000UL, "9007199254740992")]
    [InlineData(0xc340000000000000UL, "-9007199254740992")]
    [InlineData(0x4430000000000000UL, "295147905179352830000")]
    [InlineData(0x44b52d02c7e14af5UL, "9.999999999999997e+22")]
    [InlineData(0x44b52d02c7e14af6UL, "1e+23")]
    [InlineData(0x44b52d02c7e14af7UL, "1.0000000000000001e+23")]
    [InlineData(0x444b1ae4d6e2ef4eUL, "999999999999999700000")]
    [InlineData(0x444b1ae4d6e2ef4fUL, "999999999999999900000")]
    [InlineData(0x444b1ae4d6e2ef50UL, "1e+21")]
    [InlineData(0x3eb0c6f7a0b5ed8cUL, "9.999999999999997e-7")]
    [InlineData(0x3eb0c6f7a0b5ed8dUL, "0.000001")]
    [InlineData(0x41b3de4355555553UL, "333333333.3333332")]
    [InlineData(0x41b3de4355555554UL, "333333333.33333325")]
    [InlineData(0x41b3de4355555555UL, "333333333.3333333")]
    [InlineData(0x41b3de4355555556UL, "333333333.3333334")]
    [InlineData(0x41b3de4355555557UL, "333333333.33333343")]
    [InlineData(0xbecbf647612f3696UL, "-0.0000033333333333333333")]
    [InlineData(0x43143ff3c1cb0959UL, "1424953923781206.2")]
    public void Numbers_are_written_as_ECMAScript_writes_them(ulong bits, string expected)
    {
        var number = BitConverter.UInt64BitsToDouble(bits).ToString("R", CultureInfo.InvariantCulture);

        Assert.Equal($"[{expected}]", Canonical($"[{number}]"));
    }

    [Fact]
    public void Spelling_of_the_input_does_not_change_the_result()
    {
        Assert.Equal("{\"a\":\"é/\",\"b\":1}", Canonical("{ \"b\" : 1.0 , \"a\" : \"\\u00e9\\/\" }"));
    }

    [Fact]
    public void Unicode_is_not_normalised()
    {
        Assert.NotEqual(Canonical("\"\\u00e9\""), Canonical("\"e\\u0301\""));
    }

    [Theory]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"a\":1,\"\\u0061\":2}")]
    [InlineData("{\"x\":[{\"a\":1,\"a\":1}]}")]
    [InlineData("{\"a\":\"\\ud800\"}")]
    [InlineData("{\"a\":\"\\udc00x\"}")]
    [InlineData("{\"\\ud800\":1}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{\"a\":1} // note")]
    [InlineData("{\"a\":1}{}")]
    [InlineData("[1e400]")]
    [InlineData("[NaN]")]
    [InlineData("")]
    public void Ambiguous_or_invalid_JSON_is_refused(string json)
    {
        Assert.ThrowsAny<JsonException>(() => Canonical(json));
    }

    [Fact]
    public void Bytes_that_are_not_UTF_8_are_refused()
    {
        byte[] json = [(byte)'"', 0xC3, 0x28, (byte)'"'];

        Assert.ThrowsAny<JsonException>(() => CanonicalJson.Canonicalize(json));
    }
}

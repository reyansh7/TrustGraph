using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace TrustGraph.IntegrationTests;

/// <summary>Creating an entity: what is accepted, and that a retry never creates a second one.</summary>
public sealed class ApiEntityTests(SharedApi shared) : IClassFixture<SharedApi>
{
    private const string Ada = """{"kind":"person","displayName":"Ada"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Api Api => shared.Api;

    // A principal of its own for each test, so that keys and rows do not meet.
    private readonly string _subject = Guid.NewGuid().ToString();

    private string Token => shared.Identity.Token(_subject, ["ingest"]);

    private string Principal => JsonSerializer.Serialize(new[] { "bearer", shared.Identity.Issuer, _subject });

    private Task<List<string>> EntitiesAsync() => Api.Database.QueryAsync(
        $"SELECT kind || '|' || display_name FROM entities WHERE ingested_by = '{Principal}' ORDER BY created_at");

    [Fact]
    public async Task Creating_returns_the_id_of_a_row_that_records_who_made_it()
    {
        using var response = await Api.CreateEntityAsync(Token, "k1", Ada, cancellationToken: Cancel);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var id = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel)).RootElement.GetProperty("id").GetGuid();
        Assert.Equal(7, id.Version);
        Assert.Equal(["person|Ada"], await EntitiesAsync());
        Assert.Equal([id.ToString()], await Api.Database.QueryAsync($"SELECT id FROM entities WHERE ingested_by = '{Principal}'"));
    }

    [Fact]
    public async Task A_repeated_key_returns_the_same_bytes_and_creates_nothing()
    {
        var first = await CreateAsync("k1", Ada);

        var repeated = await CreateAsync("k1", Ada);
        var respelled = await CreateAsync("k1", " { \"displayName\" : \"\\u0041da\",\n \"kind\" : \"person\" } ");

        Assert.Equal(first, repeated);
        Assert.Equal(first, respelled);
        Assert.Single(await EntitiesAsync());
    }

    [Fact]
    public async Task A_reused_key_with_another_body_is_a_conflict()
    {
        await CreateAsync("k1", Ada);

        using var response = await Api.CreateEntityAsync(
            Token, "k1", """{"kind":"person","displayName":"Grace"}""", cancellationToken: Cancel);

        var problem = await Api.ProblemAsync(response, 409, Cancel);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", problem.GetProperty("code").GetString());
        Assert.Equal(["person|Ada"], await EntitiesAsync());
    }

    [Fact]
    public async Task A_key_belongs_to_the_principal_who_used_it()
    {
        var mine = await CreateAsync("shared-key", Ada);

        using var response = await Api.CreateEntityAsync(
            shared.Identity.Token(_subject + "-other", ["ingest"]), "shared-key", Ada, cancellationToken: Cancel);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual(mine, await response.Content.ReadAsStringAsync(Cancel));
        Assert.Single(await EntitiesAsync());
    }

    [Fact]
    public async Task Identical_requests_at_the_same_time_create_one_entity()
    {
        var token = Token;

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Api.CreateEntityAsync(token, "burst", Ada, cancellationToken: Cancel)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync(Cancel)));
        Assert.Single(bodies.Distinct());
        Assert.Single(await EntitiesAsync());
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Theory]
    [InlineData("""{"displayName":"Ada"}""", "kind")]
    [InlineData("""{"kind":"robot","displayName":"Ada"}""", "kind")]
    [InlineData("""{"kind":1,"displayName":"Ada"}""", "kind")]
    [InlineData("""{"kind":"person"}""", "displayName")]
    [InlineData("""{"kind":"person","displayName":""}""", "displayName")]
    [InlineData("""{"kind":"person","displayName":null}""", "displayName")]
    [InlineData("""{"kind":"person","displayName":"a\u0000b"}""", "displayName")]
    [InlineData("""{"kind":"person","displayName":"Ada","note":"x"}""", "note")]
    [InlineData("""[1]""", "body")]
    [InlineData("""{"kind":"person","kind":"person","displayName":"Ada"}""", "body")]
    [InlineData("""{"kind":"person","displayName":"\ud800"}""", "body")]
    [InlineData("""{"kind":"person",""", "body")]
    [InlineData("", "body")]
    public async Task An_invalid_body_is_refused_and_does_not_use_up_the_key(string body, string field)
    {
        using var refused = await Api.CreateEntityAsync(Token, "k1", body, cancellationToken: Cancel);

        var problem = await Api.ProblemAsync(refused, 400, Cancel);
        Assert.Contains(field, problem.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()));
        Assert.Empty(await EntitiesAsync());
        await CreateAsync("k1", Ada);
    }

    [Fact]
    public async Task The_name_limit_counts_characters_not_UTF_16_units()
    {
        var emoji = string.Concat(Enumerable.Repeat("\U0001F600", 200));

        await CreateAsync("k1", $$"""{"kind":"organisation","displayName":"{{emoji}}"}""");
        using var tooLong = await Api.CreateEntityAsync(
            Token, "k2", $$"""{"kind":"organisation","displayName":"{{emoji}}x"}""", cancellationToken: Cancel);

        await Api.ProblemAsync(tooLong, 400, Cancel);
        Assert.Equal([$"organisation|{emoji}"], await EntitiesAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("201")]
    public async Task The_idempotency_key_is_required_and_bounded(string? key)
    {
        using var response = await Api.CreateEntityAsync(
            Token, key == "201" ? new string('k', 201) : key, Ada, cancellationToken: Cancel);

        var problem = await Api.ProblemAsync(response, 400, Cancel);
        Assert.Equal("Idempotency-Key", problem.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(await EntitiesAsync());
    }

    [Fact]
    public async Task A_key_of_200_characters_is_accepted() => await CreateAsync(new string('k', 200), Ada);

    // HttpClient joins repeated headers into one line, so two lines are written by hand.
    [Fact]
    public async Task Two_idempotency_keys_are_refused()
    {
        var port = Api.Client.BaseAddress!.Port;
        using var connection = new TcpClient();
        await connection.ConnectAsync(IPAddress.Loopback, port, Cancel);
        var stream = connection.GetStream();
        var request = $"POST /api/v1/entities HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer {Token}\r\n"
            + "Idempotency-Key: a\r\nIdempotency-Key: b\r\nContent-Type: application/json\r\n"
            + $"Content-Length: {Ada.Length}\r\nConnection: close\r\n\r\n{Ada}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), Cancel);

        using var reader = new StreamReader(stream, Encoding.ASCII);
        var response = await reader.ReadToEndAsync(Cancel);

        Assert.StartsWith("HTTP/1.1 400", response, StringComparison.Ordinal);
        Assert.Contains("Idempotency-Key", response, StringComparison.Ordinal);
        Assert.Empty(await EntitiesAsync());
    }

    [Fact]
    public async Task Only_JSON_is_read()
    {
        using var response = await Api.CreateEntityAsync(Token, "k1", Ada, "text/plain", Cancel);

        await Api.ProblemAsync(response, 400, Cancel);
        Assert.Empty(await EntitiesAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_over_the_limit_is_refused(bool chunked)
    {
        var body = $$"""{"kind":"person","displayName":"Ada","note":"{{new string('x', 70_000)}}"}""";
        using var request = Api.Request(HttpMethod.Post, "/api/v1/entities", Token);
        request.Headers.Add("Idempotency-Key", "big");
        request.Headers.TransferEncodingChunked = chunked;
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await Api.Client.SendAsync(request, Cancel);

        await Api.ProblemAsync(response, 413, Cancel);
        Assert.Empty(await EntitiesAsync());
    }

    private async Task<string> CreateAsync(string key, string body)
    {
        using var response = await Api.CreateEntityAsync(Token, key, body, cancellationToken: Cancel);
        var text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {text}");
        return text;
    }
}

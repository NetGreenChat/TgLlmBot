using System.Collections.Concurrent;
using System.Net;
using System.Text;
using TgLlmBot.Services.OpenRouter;

namespace TgLlmBot.Tests.Telegram;

public sealed class KeyUsageProviderTests : IDisposable
{
    private const string KeyInfoJson = """{"data":{"label":"sk-or-v1-abc","limit":10.5,"limit_remaining":8.25,"usage":2.25,"is_free_tier":false}}""";

    private readonly KeyInfoServer _server = new();

    public void Dispose()
    {
        _server.Dispose();
    }

    [Theory]
    [InlineData("https://openrouter.ai/api/v1", "https://openrouter.ai/api/v1/key")]
    [InlineData("https://openrouter.ai/api/v1/", "https://openrouter.ai/api/v1/key")]
    [InlineData("http://192.168.1.20:8000/v1", "http://192.168.1.20:8000/v1/key")]
    [InlineData("http://localhost:1234", "http://localhost:1234/key")]
    [InlineData("https://llm.example/v1?api-version=1", "https://llm.example/v1/key?api-version=1")]
    public void KeyInfoUri_IsOnTheLlmHost(string endpoint, string expected)
    {
        var options = new DefaultOpenRouterKeyUsageProviderOptions(new(endpoint), "key");

        Assert.Equal(new Uri(expected), options.KeyInfoUri);
    }

    [Fact]
    public async Task Request_GoesToLlmHostWithBearerKey()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, KeyInfoJson);
        using var provider = CreateProvider("http://192.168.1.20:8000/v1");

        var stats = await provider.GetOpenRouterKeyUsageAsync(CancellationToken.None);

        var request = Assert.Single(_server.Requests);
        Assert.Equal("http://192.168.1.20:8000/v1/key", request.Uri);
        Assert.Equal("Bearer sk-secret", request.Authorization);
        Assert.Equal(2.25m, stats.Usage);
        Assert.Equal(8.25m, stats.Remaining);
        Assert.Equal(10.5m, stats.Limit);
    }

    [Fact]
    public async Task KeyWithoutLimit_IsParsed()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, """{"data":{"limit":null,"limit_remaining":null,"usage":0.5}}""");
        using var provider = CreateProvider();

        var stats = await provider.GetOpenRouterKeyUsageAsync(CancellationToken.None);

        Assert.Equal(0.5m, stats.Usage);
        Assert.Null(stats.Limit);
        Assert.Null(stats.Remaining);
    }

    [Fact]
    public async Task FreshResult_IsServedFromCache()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, KeyInfoJson);
        using var provider = CreateProvider();

        await provider.GetOpenRouterKeyUsageAsync(CancellationToken.None);
        await provider.GetOpenRouterKeyUsageAsync(CancellationToken.None);

        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task ConcurrentCalls_ShareOneRequest()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, KeyInfoJson);
        _server.Delay = TimeSpan.FromMilliseconds(100);
        using var provider = CreateProvider();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => provider.GetOpenRouterKeyUsageAsync(CancellationToken.None)));

        Assert.Single(_server.Requests);
        Assert.All(results, static x => Assert.Equal(2.25m, x.Usage));
    }

    [Fact]
    public async Task ErrorStatus_Throws_AndIsNotCached()
    {
        _server.Respond = static _ => Json(HttpStatusCode.Unauthorized, """{"error":{"message":"No auth credentials found","code":401}}""");
        using var provider = CreateProvider();

        await Assert.ThrowsAsync<HttpRequestException>(() => provider.GetOpenRouterKeyUsageAsync(CancellationToken.None));
        _server.Respond = static _ => Json(HttpStatusCode.OK, KeyInfoJson);
        var stats = await provider.GetOpenRouterKeyUsageAsync(CancellationToken.None);

        Assert.Equal(2.25m, stats.Usage);
        Assert.Equal(2, _server.Requests.Count);
    }

    [Fact]
    public async Task ResponseWithoutData_Throws()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, """{"error":"not openrouter"}""");
        using var provider = CreateProvider();

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetOpenRouterKeyUsageAsync(CancellationToken.None));
    }

    [Fact]
    public async Task HangingServer_TimesOutQuickly()
    {
        _server.Respond = static _ => Json(HttpStatusCode.OK, KeyInfoJson);
        _server.Delay = TimeSpan.FromMinutes(5);
        using var provider = CreateProvider(requestTimeout: TimeSpan.FromMilliseconds(300));

        var error = await Assert.ThrowsAsync<TimeoutException>(() => provider.GetOpenRouterKeyUsageAsync(CancellationToken.None));

        Assert.DoesNotContain("http", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private DefaultOpenRouterKeyUsageProvider CreateProvider(string endpoint = "https://openrouter.ai/api/v1", TimeSpan? requestTimeout = null)
    {
        return new(
            new SingleHandlerHttpClientFactory(_server),
            new(new(endpoint), "sk-secret", requestTimeout),
            TimeProvider.System);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
    {
        return new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class KeyInfoServer : HttpMessageHandler
    {
        public ConcurrentQueue<(string Uri, string? Authorization)> Requests { get; } = new();

        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = static _ => new(HttpStatusCode.NotFound);

        public TimeSpan Delay { get; set; } = TimeSpan.Zero;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            return Respond(request);
        }
    }

    private sealed class SingleHandlerHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(DefaultOpenRouterKeyUsageProvider.HttpClientName, name);
            return new(handler, false);
        }
    }
}

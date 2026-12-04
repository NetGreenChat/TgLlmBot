using System.ClientModel;
using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.AI;
using TgLlmBot.Services.Llm;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class LlmRetryPolicyTests
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task ServerError_IsRetriedOnceAfterDelay()
    {
        using var server = new FakeLlmServer(static (_, _) => FakeLlmServer.ErrorResponse(HttpStatusCode.InternalServerError, "boom"));
        using var client = CreateChatClient(server, TimeSpan.FromSeconds(30));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync("привет", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(2, server.Requests.Count);
        Assert.True(stopwatch.Elapsed >= RetryDelay - TimeSpan.FromMilliseconds(20));
    }

    [Fact]
    public async Task ServerErrorThenSuccess_ReturnsAnswer()
    {
        using var server = new FakeLlmServer(static (index, _) => index == 0
            ? FakeLlmServer.ErrorResponse(HttpStatusCode.BadGateway, "restarting")
            : FakeLlmServer.TextResponse("готово"));
        using var client = CreateChatClient(server, TimeSpan.FromSeconds(30));

        var response = await client.GetResponseAsync("привет", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("готово", response.Text);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task BadRequest_IsNotRetried()
    {
        using var server = new FakeLlmServer(static (_, _) => FakeLlmServer.ErrorResponse(HttpStatusCode.BadRequest, "video decode error"));
        using var client = CreateChatClient(server, TimeSpan.FromSeconds(30));

        var exception = await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync("привет", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(400, exception.Status);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Timeout_IsNotRetried()
    {
        using var server = new HangingServer();
        using var client = CreateChatClient(server, TimeSpan.FromMilliseconds(300));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetResponseAsync("привет", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, server.Requests);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ConnectionFailure_IsRetriedOnce()
    {
        using var server = new FailingServer();
        using var client = CreateChatClient(server, TimeSpan.FromSeconds(30));

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("привет", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(2, server.Requests);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "HttpClient живёт столько же, сколько транспорт клиента")]
    private static IChatClient CreateChatClient(HttpMessageHandler handler, TimeSpan networkTimeout)
    {
        var options = new OpenAI.OpenAIClientOptions
        {
            Endpoint = new Uri("http://llm.test/v1"),
            NetworkTimeout = networkTimeout,
            RetryPolicy = new LlmRetryPolicy(1, RetryDelay, null),
            Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(CreateHttpClient(handler))
        };
        return new OpenAI.OpenAIClient(new ApiKeyCredential("test-key"), options)
            .GetChatClient(FakeLlmServer.Model)
            .AsIChatClient();
    }

    private static HttpClient CreateHttpClient(HttpMessageHandler handler)
    {
        return new(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>
    ///     Сервер, который принял запрос и молчит.
    /// </summary>
    private sealed class HangingServer : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable");
        }
    }

    /// <summary>
    ///     Сервер, до которого не достучаться.
    /// </summary>
    private sealed class FailingServer : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            throw new HttpRequestException("Connection refused (llm.test:80)");
        }
    }
}

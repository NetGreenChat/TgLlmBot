using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm.Descriptions;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultMediaDescriberTests
{
    [Fact]
    public async Task DescribeAsync_ReturnsDescriptionWithoutOutputTokenLimit()
    {
        using var chatClient = new RecordingChatClient(Reply("Кот машет лапой.", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        var result = await describer.DescribeAsync(Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo), TestContext.Current.CancellationToken);

        Assert.Equal(MediaDescriptionStatus.Described, result.Status);
        Assert.Equal("Кот машет лапой.", result.Description);
        // Потолок длины описания задан промптом: лимит токенов только обрывал бы его на полуслове
        Assert.Null(chatClient.LastOptions?.MaxOutputTokens);
    }

    [Fact]
    public async Task DescribeAsync_ReportsDescriptionCutByTokenLimitAsTruncated()
    {
        using var chatClient = new RecordingChatClient(Reply("Кот машет лапой и", ChatFinishReason.Length));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        var result = await describer.DescribeAsync(Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo), TestContext.Current.CancellationToken);

        Assert.Equal(MediaDescriptionStatus.Truncated, result.Status);
        Assert.Equal("Кот машет лапой и", result.Description);
    }

    [Fact]
    public async Task DescribeAsync_DropsReasoningLeftInTheReply()
    {
        using var chatClient = new RecordingChatClient(Reply("The GIF shows a cat begging for pizza.</think:opensource>Чёрный кот выпрашивает пиццу.", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        var result = await describer.DescribeAsync(Request(PreparedMedia.VideoFile([0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70], "video/mp4"), DbMediaKind.Animation, isAnimated: true), TestContext.Current.CancellationToken);

        Assert.Equal(MediaDescriptionStatus.Described, result.Status);
        Assert.Equal("Чёрный кот выпрашивает пиццу.", result.Description);
    }

    [Fact]
    public async Task DescribeAsync_ReplacesLoneSurrogates()
    {
        using var chatClient = new RecordingChatClient(Reply("смайлик \uD83D сломан", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        var result = await describer.DescribeAsync(Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo), TestContext.Current.CancellationToken);

        Assert.Equal("смайлик � сломан", result.Description);
    }

    [Fact]
    public async Task DescribeAsync_TreatsEmptyReplyAsTransientFailure()
    {
        using var chatClient = new RecordingChatClient(Reply("   ", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        var result = await describer.DescribeAsync(Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo), TestContext.Current.CancellationToken);

        Assert.Equal(MediaDescriptionStatus.TransientFailure, result.Status);
        Assert.False(result.HasDescription);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, MediaDescriptionStatus.PermanentFailure)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, MediaDescriptionStatus.PermanentFailure)]
    [InlineData(HttpStatusCode.RequestTimeout, MediaDescriptionStatus.TransientFailure)]
    [InlineData(HttpStatusCode.TooManyRequests, MediaDescriptionStatus.TransientFailure)]
    [InlineData(HttpStatusCode.InternalServerError, MediaDescriptionStatus.TransientFailure)]
    [InlineData(HttpStatusCode.ServiceUnavailable, MediaDescriptionStatus.TransientFailure)]
    public async Task DescribeAsync_ClassifiesModelServerErrors(HttpStatusCode status, MediaDescriptionStatus expected)
    {
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent("""{"error":{"message":"video decode error","type":"BadRequestError"}}""", Encoding.UTF8, "application/json")
        });

        var result = await DescribeThroughOpenAiClientAsync(handler);

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task DescribeAsync_TreatsUnreachableServerAsTransientFailure()
    {
        using var handler = new StubHttpHandler(static _ => throw new HttpRequestException("Connection refused (192.0.2.1:8000)"));

        var result = await DescribeThroughOpenAiClientAsync(handler);

        Assert.Equal(MediaDescriptionStatus.TransientFailure, result.Status);
    }

    [Fact]
    public async Task DescribeAsync_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var chatClient = new RecordingChatClient(Reply("описание", ChatFinishReason.Stop), cancellation.Cancel);
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => describer.DescribeAsync(
            Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo),
            cancellation.Token));
    }

    [Fact]
    public async Task DescribeAsync_ExplainsGrayBackgroundOfRenderedAnimatedSticker()
    {
        using var chatClient = new RecordingChatClient(Reply("описание", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);
        var animation = new RenderedAnimation([[0xFF, 0xD8, 0xFF, 0xD9]], 8, 8, 60, [0], 180, TimeSpan.FromSeconds(3));

        await describer.DescribeAsync(Request(PreparedMedia.RenderedVideo(animation), DbMediaKind.Sticker, isAnimated: true), TestContext.Current.CancellationToken);

        var prompt = chatClient.LastUserText;
        Assert.Contains("перерисован в короткое видео", prompt, StringComparison.Ordinal);
        // Та же оговорка, что уйдёт и в основной запрос, - про серую подложку вместо прозрачного фона
        Assert.Contains(PreparedMedia.RenderedAnimationBackgroundNote, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Белый фон", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DescribeAsync_ExplainsTransparentBackgroundOfVideoSticker()
    {
        using var chatClient = new RecordingChatClient(Reply("описание", ChatFinishReason.Stop));
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);

        await describer.DescribeAsync(Request(PreparedMedia.VideoFile([0x1A, 0x45, 0xDF, 0xA3], "video/webm"), DbMediaKind.Sticker, isAnimated: true), TestContext.Current.CancellationToken);

        var prompt = chatClient.LastUserText;
        Assert.Contains("Прозрачный фон стикера", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("перерисован", prompt, StringComparison.Ordinal);
    }

    private static async Task<MediaDescriptionResult> DescribeThroughOpenAiClientAsync(StubHttpHandler handler)
    {
        using var httpClient = new HttpClient(handler);
        using var transport = new HttpClientPipelineTransport(httpClient);
        var openAiClient = new OpenAIClient(
            new ApiKeyCredential("test"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("http://llm.test/v1"),
                // Без повторов: классификацию проверяем по первому же ответу
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = transport
            });
        using var chatClient = openAiClient.GetChatClient("model").AsIChatClient();
        var describer = new DefaultMediaDescriber(chatClient, NullLogger<DefaultMediaDescriber>.Instance);
        return await describer.DescribeAsync(Request(PreparedMedia.Image([1, 2, 3], "image/png"), DbMediaKind.Photo), TestContext.Current.CancellationToken);
    }

    private static MediaDescriptionRequest Request(PreparedMedia media, DbMediaKind kind, bool isAnimated = false)
    {
        return new(media, kind, isAnimated, null, null);
    }

    private static ChatResponse Reply(string text, ChatFinishReason finishReason)
    {
        return new(new ChatMessage(ChatRole.Assistant, text))
        {
            FinishReason = finishReason
        };
    }

    private sealed class RecordingChatClient(ChatResponse response, Action? onCall = null) : IChatClient
    {
        public ChatOptions? LastOptions { get; private set; }

        public string LastUserText { get; private set; } = string.Empty;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            var user = messages.Last(static x => x.Role == ChatRole.User);
            Assert.Contains(user.Contents, static content => content is AttachedMediaContent);
            LastUserText = user.Text;
            onCall?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(response);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(respond(request));
        }
    }
}

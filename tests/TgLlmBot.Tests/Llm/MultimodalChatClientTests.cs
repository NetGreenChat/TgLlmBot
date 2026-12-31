using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Chat;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Media;
using TgLlmBot.Tests.Llm.Fakes;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace TgLlmBot.Tests.Llm;

/// <summary>
///     Golden-тесты формы тела запроса с вложениями.
/// </summary>
public class MultimodalChatClientTests
{
    /// <summary>
    ///     Результат инструмента - JSON-текст. Экранированный один раз, он даёт в теле только «\"»;
    ///     экранированный дважды - «\\\"».
    /// </summary>
    private const string ToolResultJson = "{\"city\":\"Москва\",\"temp_c\":-3,\"conditions\":\"снег\"}";

    private static readonly byte[] ImageBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0xFB, 0xFF];

    private static readonly byte[] VideoBytes = [0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0xFB, 0xEF];

    [Fact]
    public async Task GetResponseAsync_WritesOneMessagesArrayWithMediaBeforeText()
    {
        using var server = new FakeLlmServer();
        using var client = new MultimodalChatClient(server.CreateChatClient(), false);
        var image = PreparedMedia.Image(ImageBytes, "image/png");
        var video = PreparedMedia.VideoFile(VideoBytes, "video/mp4");
        ChatMessage[] messages =
        [
            new(ChatRole.System, "Системный промпт"),
            new(ChatRole.User, [new AttachedMediaContent(image), new AttachedMediaContent(video), new TextContent("Что на картинке и в видео?")])
        ];

        await client.GetResponseAsync(messages, new ChatOptions(), TestContext.Current.CancellationToken);

        var body = Assert.Single(server.Requests);
        Assert.Single(Regex.Matches(body, "\"messages\"\\s*:"));
        Assert.DoesNotContain("media_io_kwargs", body, StringComparison.Ordinal);
        // Base64 и кириллица не экранируются - иначе тело распухает
        Assert.DoesNotContain("\\u002B", body, StringComparison.Ordinal);
        Assert.Contains("Системный промпт", body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        var sent = document.RootElement.GetProperty("messages");
        Assert.Equal(2, sent.GetArrayLength());
        Assert.Equal("{\"role\":\"system\",\"content\":\"Системный промпт\"}", sent[0].GetRawText());
        Assert.Equal("user", sent[1].GetProperty("role").GetString());
        var content = sent[1].GetProperty("content");
        Assert.Equal(["image_url", "video_url", "text"], content.EnumerateArray().Select(static x => x.GetProperty("type").GetString()));
        Assert.Equal(image.DataUrl, content[0].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal(video.DataUrl, content[1].GetProperty("video_url").GetProperty("url").GetString());
        Assert.Equal("Что на картинке и в видео?", content[2].GetProperty("text").GetString());
    }

    [Fact]
    public async Task GetResponseAsync_KeepsOrderOfTextAndMedia()
    {
        using var server = new FakeLlmServer();
        using var client = new MultimodalChatClient(server.CreateChatClient(), false);
        var image = PreparedMedia.Image(ImageBytes, "image/png");
        var video = PreparedMedia.VideoFile(VideoBytes, "video/mp4");
        ChatMessage[] messages =
        [
            new(ChatRole.User,
            [
                new TextContent("История \"чата\"\n\n"),
                new AttachedMediaContent(image),
                new TextContent("между"),
                new AttachedMediaContent(video),
                new TextContent("Что тут?")
            ])
        ];

        await client.GetResponseAsync(messages, new ChatOptions(), TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(server.Requests));
        var content = document.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal(["text", "image_url", "text", "video_url", "text"], content.EnumerateArray().Select(static x => x.GetProperty("type").GetString()));
        // Текст перед вложением сервер модели берёт из prefix cache - он обязан дойти буква в букву
        Assert.Equal("История \"чата\"\n\n", content[0].GetProperty("text").GetString());
        Assert.Equal(image.DataUrl, content[1].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("между", content[2].GetProperty("text").GetString());
        Assert.Equal(video.DataUrl, content[3].GetProperty("video_url").GetProperty("url").GetString());
        Assert.Equal("Что тут?", content[4].GetProperty("text").GetString());
    }

    [Fact]
    public async Task GetResponseAsync_AppliesItsPatchesOnTopOfCallerFactoryWithoutMutatingCallerOptions()
    {
        using var server = new FakeLlmServer();
        using var client = new MultimodalChatClient(server.CreateChatClient(), false);
        Func<IChatClient, object?> callerFactory = static _ =>
        {
            var raw = new ChatCompletionOptions
            {
                MaxOutputTokenCount = 123
            };
#pragma warning disable SCME0001
            raw.Patch.Set("$.chat_template_kwargs.enable_thinking"u8, true);
            raw.Patch.Set("$.custom_flag"u8, "caller");
#pragma warning restore SCME0001
            return raw;
        };
        var options = new ChatOptions
        {
            RawRepresentationFactory = callerFactory
        };

        await client.GetResponseAsync(MessagesWithImage(), options, TestContext.Current.CancellationToken);

        Assert.Same(callerFactory, options.RawRepresentationFactory);
        using var document = JsonDocument.Parse(Assert.Single(server.Requests));
        var root = document.RootElement;
        Assert.Equal(123, root.GetProperty("max_completion_tokens").GetInt32());
        Assert.True(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
        Assert.Equal("caller", root.GetProperty("custom_flag").GetString());
        Assert.Equal("image_url", root.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task GetResponseAsync_DisableThinkingWinsOverCallerPatch()
    {
        using var server = new FakeLlmServer();
        using var client = new MultimodalChatClient(server.CreateChatClient(), true);
        var options = new ChatOptions
        {
            RawRepresentationFactory = static _ =>
            {
                var raw = new ChatCompletionOptions();
#pragma warning disable SCME0001
                raw.Patch.Set("$.chat_template_kwargs.enable_thinking"u8, true);
#pragma warning restore SCME0001
                return raw;
            }
        };

        await client.GetResponseAsync(MessagesWithImage(), options, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(server.Requests));
        Assert.False(document.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
    }

    [Fact]
    public async Task GetResponseAsync_SerializesToolRoundExactlyLikeConnector()
    {
        // Раунд tool-loop'а: вызов инструмента и его результат - так, как их оставляет
        // FunctionInvokingChatClient с нашим вызывателем инструментов (текст MCP - строкой)
        var toolCall = new ChatMessage(ChatRole.Assistant,
        [
            new FunctionCallContent("call_1", "get_weather", new Dictionary<string, object?>
            {
                ["city"] = "Москва"
            })
        ]);
        var toolResult = new ChatMessage(ChatRole.Tool,
        [
            new FunctionResultContent("call_1", LlmToolInvoker.ToText(new TextContent(ToolResultJson))),
            new FunctionResultContent("call_2", LlmToolInvoker.ToText(JsonSerializer.SerializeToElement(new
            {
                provider = "http://llm.test",
                model = "test-model"
            }, AIJsonUtilities.DefaultOptions)))
        ]);

        using var mediaServer = new FakeLlmServer();
        using (var client = new MultimodalChatClient(mediaServer.CreateChatClient(), false))
        {
            await client.GetResponseAsync([.. MessagesWithImage(), toolCall, toolResult], new ChatOptions(), TestContext.Current.CancellationToken);
        }

        using var plainServer = new FakeLlmServer();
        using (var connector = plainServer.CreateChatClient())
        {
            await connector.GetResponseAsync([new ChatMessage(ChatRole.User, "Что на картинке?"), toolCall, toolResult], new ChatOptions(), TestContext.Current.CancellationToken);
        }

        using var withMedia = JsonDocument.Parse(Assert.Single(mediaServer.Requests));
        using var withoutMedia = JsonDocument.Parse(Assert.Single(plainServer.Requests));
        var mediaMessages = withMedia.RootElement.GetProperty("messages");
        var plainMessages = withoutMedia.RootElement.GetProperty("messages");
        Assert.Equal(plainMessages.GetArrayLength(), mediaMessages.GetArrayLength());
        for (var i = 1; i < plainMessages.GetArrayLength(); i++)
        {
            Assert.Equal(plainMessages[i].GetRawText(), mediaMessages[i].GetRawText());
        }

        // Результат инструмента - тот самый текст, экранированный один раз, без обёртки {"$type":"text",...}
        var tool = mediaMessages[2];
        Assert.Equal("tool", tool.GetProperty("role").GetString());
        Assert.Equal(ToolResultJson, tool.GetProperty("content").GetString());
        Assert.Equal("{\"provider\":\"http://llm.test\",\"model\":\"test-model\"}", mediaMessages[3].GetProperty("content").GetString());
        var rawBody = mediaServer.Requests[0];
        Assert.DoesNotContain("$type", rawBody, StringComparison.Ordinal);
        Assert.DoesNotContain("\\\\\\\"", rawBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FunctionInvocation_SendsMediaOnEveryRoundAndPlainToolResults()
    {
        using var server = new FakeLlmServer(static (index, _) => index == 0 ? ToolCallResponse() : FakeLlmServer.TextResponse("Москва, снег"));
        var weather = AIFunctionFactory.Create(
            static (string city) => new TextContent(ToolResultJson),
            "get_weather",
            "Погода в городе");
        using var multimodal = new MultimodalChatClient(server.CreateChatClient(), false);
        using var pipeline = LlmChatPipeline.Create(multimodal, () => [weather], NullLoggerFactory.Instance);

        var response = await pipeline.GetResponseAsync(MessagesWithImage(), new ChatOptions(), TestContext.Current.CancellationToken);

        Assert.Equal("Москва, снег", response.Messages[^1].Text);
        Assert.Equal(2, server.Requests.Count);
        using var second = JsonDocument.Parse(server.Requests[1]);
        var messages = second.RootElement.GetProperty("messages");
        Assert.Equal(["user", "assistant", "tool"], messages.EnumerateArray().Select(static x => x.GetProperty("role").GetString()));
        Assert.Equal("image_url", messages[0].GetProperty("content")[0].GetProperty("type").GetString());
        Assert.Equal(ToolResultJson, messages[2].GetProperty("content").GetString());
    }

    [Fact]
    public async Task FunctionInvocation_LastRoundKeepsMediaNoticeAndStop()
    {
        // Модель вызывает инструмент, пока он есть в запросе: последний раунд уходит без него
        using var server = new FakeLlmServer(static (_, body) => body.Contains("\"tools\"", StringComparison.Ordinal)
            ? ToolCallResponse()
            : FakeLlmServer.TextResponse("Москва, снег"));
        var weather = AIFunctionFactory.Create(
            static (string city) => new TextContent(ToolResultJson),
            "get_weather",
            "Погода в городе");
        using var multimodal = new MultimodalChatClient(server.CreateChatClient(), false);
        using var pipeline = LlmChatPipeline.Create(multimodal, () => [weather], NullLoggerFactory.Instance);

        await pipeline.GetResponseAsync(MessagesWithImage(), new ChatOptions(), TestContext.Current.CancellationToken);

        Assert.Equal(LlmChatPipeline.MaxToolIterations + 1, server.Requests.Count);
        using var last = JsonDocument.Parse(server.Requests[^1]);
        var root = last.RootElement;
        Assert.False(root.TryGetProperty("tools", out _));
        Assert.Equal([LlmChatPipeline.ToolCallMarkupStart], root.GetProperty("stop").EnumerateArray().Select(static x => x.GetString()));
        var messages = root.GetProperty("messages");
        Assert.Equal("image_url", messages[0].GetProperty("content")[0].GetProperty("type").GetString());
        Assert.EndsWith(LlmChatPipeline.ToolsWithdrawnNotice, messages[messages.GetArrayLength() - 1].GetProperty("content").GetString(), StringComparison.Ordinal);
    }

    private static ChatMessage[] MessagesWithImage()
    {
        return
        [
            new(ChatRole.User, [new AttachedMediaContent(PreparedMedia.Image(ImageBytes, "image/png")), new TextContent("Что на картинке?")])
        ];
    }

    private static HttpResponseMessage ToolCallResponse()
    {
        const string json = """{"id":"1","object":"chat.completion","created":1,"model":"test-model","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"get_weather","arguments":"{\"city\":\"Москва\"}"}}]},"finish_reason":"tool_calls"}]}""";
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}

using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Services.Llm;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class LlmChatPipelineTests
{
    [Fact]
    public async Task ToolLoop_TellsModelOnLastRoundThatToolsAreGone()
    {
        // Модель вызывает инструмент, пока он есть в запросе (как в проде при переборе хэшей)
        using var server = new FakeLlmServer(static (_, body) => HasTools(body)
            ? FakeLlmServer.ToolCallResponse("web_fetch_exa", """{"urls":["https://example.test"]}""")
            : FakeLlmServer.TextResponse("Перебрал восемь вариантов, нужного суффикса нет."));
        var calls = 0;
        var fetch = AIFunctionFactory.Create(
            (string[] urls) =>
            {
                Interlocked.Increment(ref calls);
                return new TextContent("{\"Digest\":\"ab12\"}");
            },
            "web_fetch_exa",
            "Загрузить страницы");
        using var client = server.CreateChatClient();
        using var pipeline = LlmChatPipeline.Create(client, () => [fetch], NullLoggerFactory.Instance);

        var response = await pipeline.GetResponseAsync([new ChatMessage(ChatRole.User, "Подбери текст, у которого SHA-256 кончается на aa")], new ChatOptions(), TestContext.Current.CancellationToken);

        Assert.Equal(LlmChatPipeline.MaxToolIterations, calls);
        Assert.Equal(LlmChatPipeline.MaxToolIterations + 1, server.Requests.Count);
        Assert.All(server.Requests.Take(LlmChatPipeline.MaxToolIterations), static body =>
        {
            Assert.True(HasTools(body));
            Assert.DoesNotContain(LlmChatPipeline.ToolsWithdrawnNotice, body, StringComparison.Ordinal);
            using var request = JsonDocument.Parse(body);
            Assert.False(request.RootElement.TryGetProperty("stop", out _));
        });
        // Последний раунд - без инструментов: модель знает, что их больше нет, а начатый вызов оборвёт сервер
        var last = server.Requests[^1];
        Assert.False(HasTools(last));
        using var lastRequest = JsonDocument.Parse(last);
        Assert.Equal([LlmChatPipeline.ToolCallMarkupStart], lastRequest.RootElement.GetProperty("stop").EnumerateArray().Select(static x => x.GetString()));
        var lastMessage = lastRequest.RootElement.GetProperty("messages").EnumerateArray().Last();
        Assert.Equal("tool", lastMessage.GetProperty("role").GetString());
        Assert.Equal(
            "{\"Digest\":\"ab12\"}" + Environment.NewLine + Environment.NewLine + LlmChatPipeline.ToolsWithdrawnNotice,
            lastMessage.GetProperty("content").GetString());
        Assert.Equal("Перебрал восемь вариантов, нужного суффикса нет.", response.Messages[^1].Text);
    }

    [Fact]
    public async Task ToolLoop_TakesToolsAtRequestTime()
    {
        // MCP-инструменты появляются в списке на старте, уже после того, как клиент модели собран
        using var server = new FakeLlmServer(static (_, _) => FakeLlmServer.TextResponse("Ответ"));
        var tools = new List<AITool>();
        using var client = server.CreateChatClient();
        using var pipeline = LlmChatPipeline.Create(client, () => tools, NullLoggerFactory.Instance);
        tools.Add(AIFunctionFactory.Create(static () => "{}", "get_model_info", "Модель"));

        await pipeline.GetResponseAsync([new ChatMessage(ChatRole.User, "Ты кто?")], new ChatOptions(), TestContext.Current.CancellationToken);

        using var request = JsonDocument.Parse(Assert.Single(server.Requests));
        Assert.Equal("get_model_info", request.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
    }

    [Fact]
    public void IsLastRound_OnlyWithoutToolsRightAfterToolResults()
    {
        var round = ToolRound("первый", "второй");
        var withTools = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create(static () => "{}", "get_model_info", "Модель")]
        };
        ChatMessage[] plain = [new(ChatRole.System, "Промпт"), new(ChatRole.User, "Привет")];

        Assert.True(LlmChatPipeline.IsLastRound(round, null));
        Assert.True(LlmChatPipeline.IsLastRound(round, new ChatOptions()));
        Assert.False(LlmChatPipeline.IsLastRound(round, withTools));
        Assert.False(LlmChatPipeline.IsLastRound(plain, null));
        Assert.False(LlmChatPipeline.IsLastRound([], null));
    }

    [Fact]
    public void WithToolsWithdrawnNotice_AppendsNoticeToLastResultOnly()
    {
        var messages = ToolRound("первый", "второй");
        var originalTool = messages[^1];

        var result = LlmChatPipeline.WithToolsWithdrawnNotice(messages);

        Assert.Equal(messages.Length, result.Count);
        Assert.Equal(messages[..^1], result.Take(messages.Length - 1));
        var results = result[^1].Contents.OfType<FunctionResultContent>().ToArray();
        Assert.Equal(["call_1", "call_2"], results.Select(static x => x.CallId));
        Assert.Equal("первый", results[0].Result);
        Assert.Equal("второй" + Environment.NewLine + Environment.NewLine + LlmChatPipeline.ToolsWithdrawnNotice, results[1].Result);
        // Сообщения FunctionInvokingChatClient не меняются: это его история и его ответ вызывающему
        Assert.Same(originalTool, messages[^1]);
        Assert.Equal("второй", originalTool.Contents.OfType<FunctionResultContent>().Last().Result);
    }

    [Fact]
    public void WithToolCallStop_AddsStopToCopyOfOptions()
    {
        var options = new ChatOptions
        {
            StopSequences = ["</answer>"]
        };

        var result = LlmChatPipeline.WithToolCallStop(options);

        Assert.Equal(["</answer>", LlmChatPipeline.ToolCallMarkupStart], result.StopSequences);
        Assert.Equal(["</answer>"], options.StopSequences);
        Assert.Equal([LlmChatPipeline.ToolCallMarkupStart], LlmChatPipeline.WithToolCallStop(null).StopSequences);
    }

    private static ChatMessage[] ToolRound(string first, string second)
    {
        return
        [
            new(ChatRole.User, "Найди"),
            new(ChatRole.Assistant,
            [
                new FunctionCallContent("call_1", "web_search_exa", new Dictionary<string, object?> { ["query"] = "a" }),
                new FunctionCallContent("call_2", "web_search_exa", new Dictionary<string, object?> { ["query"] = "b" })
            ]),
            new(ChatRole.Tool, [new FunctionResultContent("call_1", first), new FunctionResultContent("call_2", second)])
        ];
    }

    private static bool HasTools(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
    }
}

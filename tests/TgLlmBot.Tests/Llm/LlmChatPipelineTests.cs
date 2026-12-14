using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Services.Llm;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class LlmChatPipelineTests
{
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
}

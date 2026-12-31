using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Configuration.Options.Tools;
using TgLlmBot.Configuration.TypedConfiguration.Tools;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Tools;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class HardwareInfoToolsTests
{
    private const string BotDescription = "Мини-ПК: 8 ядер, 16 ГБ DDR4, SSD 512 ГБ. ОС «Linux»";
    private const string InferenceDescription = "Сервер: 2 видеокарты по 24 ГБ";

    [Fact]
    public async Task EachTool_AnswersWithItsOwnDescription()
    {
        await using var provider = CreateProvider(BotDescription, InferenceDescription);

        var tools = provider.GetKeyedServices<AIFunction>(HardwareInfoTools.ToolsServiceKey).ToDictionary(static x => x.Name);

        Assert.Equal(2, tools.Count);
        Assert.Equal(BotDescription, await InvokeAsync(tools[HardwareInfoTools.BotToolName]));
        Assert.Equal(InferenceDescription, await InvokeAsync(tools[HardwareInfoTools.InferenceToolName]));
        Assert.Equal(HardwareInfoTools.BotToolHelp, tools[HardwareInfoTools.BotToolName].Description);
        Assert.Equal(HardwareInfoTools.InferenceToolHelp, tools[HardwareInfoTools.InferenceToolName].Description);
        // Ключ у них общий, без него в контейнере их не видно
        Assert.Null(provider.GetService<AIFunction>());
    }

    [Fact]
    public void DisabledTools_AreNotRegistered()
    {
        using var onlyInference = CreateProvider(null, InferenceDescription);
        using var none = CreateProvider(null, null);

        Assert.Equal(HardwareInfoTools.InferenceToolName, Assert.Single(onlyInference.GetKeyedServices<AIFunction>(HardwareInfoTools.ToolsServiceKey)).Name);
        Assert.Empty(none.GetKeyedServices<AIFunction>(HardwareInfoTools.ToolsServiceKey));
    }

    [Fact]
    public async Task ToolLoop_GivesModelTheDescriptionAsPlainText()
    {
        await using var provider = CreateProvider(BotDescription, InferenceDescription);
        var tools = provider.GetKeyedServices<AIFunction>(HardwareInfoTools.ToolsServiceKey).ToArray();
        using var server = new FakeLlmServer(static (index, _) => index == 0
            ? FakeLlmServer.ToolCallResponse(HardwareInfoTools.BotToolName)
            : FakeLlmServer.TextResponse("Работаю на мини-ПК"));
        using var pipeline = LlmChatPipeline.Create(server.CreateChatClient(), () => tools, NullLoggerFactory.Instance);

        await pipeline.GetResponseAsync([new ChatMessage(ChatRole.User, "На чём ты работаешь?")], new ChatOptions(), TestContext.Current.CancellationToken);

        Assert.Equal(2, server.Requests.Count);
        using var second = JsonDocument.Parse(server.Requests[1]);
        var messages = second.RootElement.GetProperty("messages");
        var result = messages[messages.GetArrayLength() - 1];
        Assert.Equal("tool", result.GetProperty("role").GetString());
        // Текст как есть, а не строка JSON в кавычках
        Assert.Equal(BotDescription, result.GetProperty("content").GetString());
    }

    private static ServiceProvider CreateProvider(string? bot, string? inference)
    {
        var tools = ToolsConfiguration.Convert(new ToolsOptions
        {
            BotHardware = new() { Enabled = bot is not null, Description = bot },
            InferenceHardware = new() { Enabled = inference is not null, Description = inference }
        });
        return new ServiceCollection().AddHardwareInfoTools(tools).BuildServiceProvider();
    }

    private static async Task<string?> InvokeAsync(AIFunction tool)
    {
        return LlmToolInvoker.ToText(await tool.InvokeAsync(new AIFunctionArguments(), TestContext.Current.CancellationToken));
    }
}

using System.Reflection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.Services.Llm.Descriptions;
using TgLlmBot.Services.Llm.Tools;
using TgLlmBot.Services.Telegram.RequestHandler;
using TgLlmBot.Services.Telegram.SelfInformation;

namespace TgLlmBot.Tests;

/// <summary>
///     Настоящий composition root бота собирается и все регистрации разрешимы. В окружении
///     Development хост строится с ValidateOnBuild и ValidateScopes - ошибка в DI (забытая
///     регистрация, scoped в singleton) роняет тест, а не бота на старте.
/// </summary>
public class ProgramCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositionRoot_BuildsAndResolvesServices(bool isPaid)
    {
        var create = typeof(Program).GetMethod("CreateHostApplicationBuilder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(create);
        string[] args =
        [
            "--environment=Development",
            "--Telegram:BotToken=123456:ABCDEF",
            "--Telegram:AllowedChatIds:0=-1001",
            "--Telegram:BotName=Альфа",
            "--Llm:Endpoint=http://127.0.0.1:9/v1",
            "--Llm:ApiKey=sk-test",
            "--Llm:Model=test",
            $"--Llm:IsPaid={isPaid}",
            "--Mcp:Github:Enabled=false",
            "--Mcp:Exa:Enabled=false"
        ];
        var selfInfo = new DefaultTelegramSelfInformation();
        selfInfo.SetSelf(new() { Id = 123456, IsBot = true, FirstName = "Bot", Username = "TestBot" });

        var builder = (HostApplicationBuilder) create.Invoke(null, [args, selfInfo])!;
        using var host = builder.Build();

        var services = host.Services;
        Assert.NotNull(services.GetRequiredService<ITelegramRequestHandler>());
        Assert.NotNull(services.GetRequiredService<ITelegramCommandDispatcher>());
        Assert.NotNull(services.GetRequiredService<ILlmChatHandler>());
        Assert.NotNull(services.GetRequiredService<IMediaDescriber>());
        Assert.NotEmpty(services.GetServices<IHostedService>());
    }

    /// <summary>
    ///     Настройки доходят до инструментов: в контейнере зарегистрированы только включённые.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HardwareInfoTools_AreRegisteredOnlyWhenEnabled(bool bot, bool inference)
    {
        var create = typeof(Program).GetMethod("CreateHostApplicationBuilder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(create);
        string[] args =
        [
            "--environment=Development",
            "--Telegram:BotToken=123456:ABCDEF",
            "--Telegram:AllowedChatIds:0=-1001",
            "--Llm:Endpoint=http://127.0.0.1:9/v1",
            "--Llm:ApiKey=sk-test",
            "--Llm:Model=test",
            "--Mcp:Github:Enabled=false",
            "--Mcp:Exa:Enabled=false",
            $"--Tools:BotHardware:Enabled={bot}",
            "--Tools:BotHardware:Description=Мини-ПК",
            $"--Tools:InferenceHardware:Enabled={inference}",
            "--Tools:InferenceHardware:Description=Сервер"
        ];

        var builder = (HostApplicationBuilder) create.Invoke(null, [args, new DefaultTelegramSelfInformation()])!;
        using var host = builder.Build();

        var expected = new List<string>();
        if (bot)
        {
            expected.Add(HardwareInfoTools.BotToolName);
        }

        if (inference)
        {
            expected.Add(HardwareInfoTools.InferenceToolName);
        }

        Assert.Equal(expected, host.Services.GetKeyedServices<AIFunction>(HardwareInfoTools.ToolsServiceKey).Select(static x => x.Name));
    }

    /// <summary>
    ///     Вызовы инструментов логирует сам FunctionInvokingChatClient на уровне Debug. В проде
    ///     категории Microsoft.* приглушены до Warning (переменная окружения
    ///     Logging__LogLevel__Microsoft), и правило из appsettings.json должно перебивать это.
    /// </summary>
    [Fact]
    public void ToolCallLogs_StayVisibleWhenMicrosoftCategoriesAreMuted()
    {
        var create = typeof(Program).GetMethod("CreateHostApplicationBuilder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(create);
        string[] args =
        [
            "--Logging:LogLevel:Microsoft=Warning",
            "--Telegram:BotToken=123456:ABCDEF",
            "--Telegram:AllowedChatIds:0=-1001",
            "--Llm:Endpoint=http://127.0.0.1:9/v1",
            "--Llm:ApiKey=sk-test",
            "--Llm:Model=test",
            "--Mcp:Github:Enabled=false",
            "--Mcp:Exa:Enabled=false"
        ];

        var builder = (HostApplicationBuilder) create.Invoke(null, [args, new DefaultTelegramSelfInformation()])!;
        using var host = builder.Build();

        var loggers = host.Services.GetRequiredService<ILoggerFactory>();
        Assert.True(loggers.CreateLogger("Microsoft.Extensions.AI.FunctionInvokingChatClient").IsEnabled(LogLevel.Debug));
        Assert.False(loggers.CreateLogger("Microsoft.Extensions.AI.LoggingChatClient").IsEnabled(LogLevel.Information));
    }
}

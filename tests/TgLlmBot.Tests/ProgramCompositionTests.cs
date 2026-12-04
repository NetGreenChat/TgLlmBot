using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.Services.Llm.Descriptions;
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
}

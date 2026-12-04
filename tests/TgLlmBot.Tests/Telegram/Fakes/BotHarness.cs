using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.Commands.ChatWithLlm;
using TgLlmBot.Commands.ChatWithLlm.Queues;
using TgLlmBot.Commands.DisplayHelp;
using TgLlmBot.Commands.Model;
using TgLlmBot.Commands.Ping;
using TgLlmBot.Commands.Repo;
using TgLlmBot.Commands.ResetChatSystemPrompt;
using TgLlmBot.Commands.ResetPersonalSystemPrompt;
using TgLlmBot.Commands.SetChatLimit;
using TgLlmBot.Commands.SetChatSystemPrompt;
using TgLlmBot.Commands.SetLimit;
using TgLlmBot.Commands.SetPersonalSystemPrompt;
using TgLlmBot.Commands.Shared.Admins;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Commands.ShowChatSystemPrompt;
using TgLlmBot.Commands.ShowPersonalSystemPrompt;
using TgLlmBot.Commands.Sticker;
using TgLlmBot.Commands.Usage;
using TgLlmBot.Services.DataAccess.KickedUsers;
using TgLlmBot.Services.DataAccess.Limits;
using TgLlmBot.Services.DataAccess.SystemPrompts;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Media;
using TgLlmBot.Services.OpenRouter;
using TgLlmBot.Services.OpenRouter.Models;
using TgLlmBot.Services.Telegram.Markdown;
using TgLlmBot.Services.Telegram.RequestHandler;
using TgLlmBot.Services.Telegram.SelfInformation;

namespace TgLlmBot.Tests.Telegram.Fakes;

/// <summary>
///     Бот в сборе: настоящие диспетчер, обработчики команд и обработчик апдейтов поверх фейкового
///     Bot API и фейкового хранилища.
/// </summary>
internal sealed class BotHarness : IDisposable
{
    public const long GroupChatId = -1001;

    public const long PrivateChatId = 555;

    public const long ForeignChatId = -2002;

    public const string BotName = "Альфа";

    private TelegramUpdatesReceiver? _receiver;

    /// <param name="skipMessagesOlderThan">Когда «запустился» бот.</param>
    /// <param name="pollingErrorDelay">Пауза после неудачного getUpdates.</param>
    /// <param name="isLlmPaid">LLM платная: есть команда <c>!usage</c>.</param>
    public BotHarness(DateTimeOffset? skipMessagesOlderThan = null, TimeSpan? pollingErrorDelay = null, bool isLlmPaid = false)
    {
        Bot = Api.CreateClient();
        Self = new()
        {
            Id = FakeBotApi.BotId,
            IsBot = true,
            FirstName = "Bot",
            Username = FakeBotApi.BotUsername
        };
        var selfInformation = new DefaultTelegramSelfInformation();
        selfInformation.SetSelf(Self);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostApplicationLifetime>(Lifetime);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(Bot);
        services.AddSingleton<ITelegramBotClient>(Bot);
        services.AddSingleton<ITelegramSelfInformation>(selfInformation);
        services.AddSingleton<ITelegramMarkdownConverter>(new PassThroughMarkdownConverter());
        services.AddSingleton<ITelegramMessageStorage>(Storage);
        services.AddSingleton<ISystemPromptService>(Prompts);
        services.AddSingleton<ILlmLimitsService>(Limits);
        services.AddSingleton<ITelegramKickedUsersStorage>(KickedUsers);
        services.AddSingleton<ILlmRequestQueues>(LlmQueues);
        services.AddSingleton<IMediaRecognitionQueues>(MediaQueues);
        services.AddSingleton<IMediaGroupTracker>(MediaGroups);
        services.AddSingleton<ITelegramCommandResponder, DefaultTelegramCommandResponder>();
        services.AddSingleton<IChatAdminVerifier, DefaultChatAdminVerifier>();
        services.AddSingleton(new DisplayHelpCommandHandlerOptions(BotName, isLlmPaid));
        services.AddSingleton<DisplayHelpCommandHandler>();
        services.AddSingleton<ChatWithLlmCommandHandler>();
        services.AddSingleton(new ModelCommandHandlerOptions(new("http://llm.local/v1"), "test-model", true, true, false));
        services.AddSingleton<ModelCommandHandler>();
        services.AddSingleton<PingCommandHandler>();
        services.AddSingleton<RepoCommandHandler>();
        if (isLlmPaid)
        {
            services.AddSingleton<IOpenRouterKeyUsageProvider>(KeyUsage);
            services.AddSingleton<UsageCommandHandler>();
        }

        services.AddSingleton<ResetChatSystemPromptCommandHandler>();
        services.AddSingleton<SetChatSystemPromptCommandHandler>();
        services.AddSingleton<ResetPersonalSystemPromptCommandHandler>();
        services.AddSingleton<SetPersonalSystemPromptCommandHandler>();
        services.AddSingleton<ShowPersonalSystemPromptCommandHandler>();
        services.AddSingleton<ShowChatSystemPromptCommandHandler>();
        services.AddSingleton<SetLimitCommandHandler>();
        services.AddSingleton<SetChatLimitCommandHandler>();
        services.AddSingleton<SendStickerCommandHandler>();
        services.AddSingleton(new DefaultTelegramCommandDispatcherOptions(BotName));
        services.AddSingleton<ITelegramCommandDispatcher, DefaultTelegramCommandDispatcher>();
        services.AddSingleton(new DefaultTelegramRequestHandlerOptions(
            skipMessagesOlderThan ?? DateTimeOffset.UtcNow.AddMinutes(-1),
            new HashSet<long> { GroupChatId, PrivateChatId },
            pollingErrorDelay));
        services.AddSingleton<ITelegramRequestHandler, DefaultTelegramRequestHandler>();
        Services = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    public FakeBotApi Api { get; } = new();

    public RecordingMessageStorage Storage { get; } = new();

    public FakeSystemPrompts Prompts { get; } = new();

    public FakeLimits Limits { get; } = new();

    public FakeKickedUsers KickedUsers { get; } = new();

    public FakeLlmRequestQueues LlmQueues { get; } = new();

    public FakeMediaRecognitionQueues MediaQueues { get; } = new();

    public FakeMediaGroupTracker MediaGroups { get; } = new();

    public FakeKeyUsageProvider KeyUsage { get; } = new();

    public FakeLifetime Lifetime { get; } = new();

    public TelegramBotClient Bot { get; }

    public User Self { get; }

    public ServiceProvider Services { get; }

    public ITelegramCommandDispatcher Dispatcher => Services.GetRequiredService<ITelegramCommandDispatcher>();

    public ITelegramRequestHandler RequestHandler => Services.GetRequiredService<ITelegramRequestHandler>();

    /// <summary>
    ///     Тексты всех отправленных ботом сообщений и подписей - по порядку.
    /// </summary>
    public string[] SentTexts =>
        Api.Calls
            .Where(static x => x.Method is "sendMessage" or "sendPhoto")
            .Select(static x => FakeBotApi.GetString(x.Body, "text") ?? FakeBotApi.GetString(x.Body, "caption") ?? string.Empty)
            .ToArray();

    /// <summary>
    ///     Делает участника создателем чата для проверки прав администратора.
    /// </summary>
    public void MakeCreator(long userId)
    {
        Api.ChatMember = (_, requestedUserId) => requestedUserId == userId
            ? $$"""{"status":"creator","user":{"id":{{requestedUserId}},"is_bot":false,"first_name":"Owner"},"is_anonymous":false}"""
            : $$$"""{"status":"member","user":{"id":{{{requestedUserId}}},"is_bot":false,"first_name":"U"}}""";
    }

    public Task DispatchAsync(Message message, MessageDispatchMode mode = MessageDispatchMode.Respond)
    {
        return Dispatcher.HandleMessageAsync(message, global::Telegram.Bot.Types.Enums.UpdateType.Message, mode, CancellationToken.None);
    }

    /// <summary>
    ///     Включает приём апдейтов так же, как это делает <c>Program.Main</c>.
    /// </summary>
    public TelegramUpdatesReceiver StartReceiving()
    {
        _receiver = new(Bot, RequestHandler, Lifetime, Services.GetRequiredService<ILogger<TelegramUpdatesReceiver>>());
        _receiver.Start();
        return _receiver;
    }

    public void Dispose()
    {
        // Цикл приёма живёт в фоне: без остановки он продолжал бы опрашивать уже освобождённый фейк
        _receiver?.Dispose();
        Services.Dispose();
        Lifetime.Dispose();
        Api.Dispose();
    }

}

/// <summary>
///     Статистика ключа: заданный ответ или заданная ошибка.
/// </summary>
internal sealed class FakeKeyUsageProvider : IOpenRouterKeyUsageProvider
{
    public OpenRouterStats Stats { get; set; } = new(1.5m, 8.5m, 10m);

    public Exception? FailWith { get; set; }

    public Task<OpenRouterStats> GetOpenRouterKeyUsageAsync(CancellationToken cancellationToken)
    {
        return FailWith is not null ? Task.FromException<OpenRouterStats>(FailWith) : Task.FromResult(Stats);
    }
}

/// <summary>
///     Конвертер, который ничего не конвертирует: тестам обработчиков команд разметка не важна.
/// </summary>
internal sealed class PassThroughMarkdownConverter : ITelegramMarkdownConverter
{
    public string[] ConvertToPartedTelegramMarkdown(string normalMarkdown, int partLengthLimit)
    {
        return [normalMarkdown];
    }

    public string ConvertToSolidTelegramMarkdown(string normalMarkdown)
    {
        return normalMarkdown;
    }
}

using System.Reflection;
using ModelContextProtocol.Client;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Models;
using TgLlmBot.Services.DataAccess.Limits;
using TgLlmBot.Services.DataAccess.SystemPrompts;
using TgLlmBot.Services.Mcp.Tools;
using TgLlmBot.Services.Media;
using TgLlmBot.Services.Telegram.TypingStatus;

namespace TgLlmBot.Tests.Llm.Fakes;

internal sealed class FakeLimits : ILlmLimitsService
{
    public bool Allowed { get; set; } = true;

    public int Consumed { get; private set; }

    public int Refunded { get; private set; }

    public Task<LlmUsageReservation?> TryConsumeAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        if (!Allowed)
        {
            return Task.FromResult<LlmUsageReservation?>(null);
        }

        Consumed++;
        return Task.FromResult<LlmUsageReservation?>(new(chatId, userId, DateTime.UtcNow.Date));
    }

    public Task RefundAsync(LlmUsageReservation reservation, CancellationToken cancellationToken)
    {
        Refunded++;
        return Task.CompletedTask;
    }

    public Task SetDailyLimitsAsync(long chatId, long userId, int limit, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task SetChatDailyLimitAsync(long chatId, int limit, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task RemoveDailyLimitAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task RemoveChatDailyLimitAsync(long chatId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

internal sealed class FakeSystemPrompts : ISystemPromptService
{
    /// <summary>
    ///     Дополнительная просьба любого участника в любом чате; без неё просьб нет.
    /// </summary>
    public string? UserPrompt { get; set; }

    public Task SetChatPromptAsync(long chatId, string? systemPrompt, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task ResetChatPromptAsync(long chatId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<Result<string>> GetChatPromptAsync(long chatId, CancellationToken cancellationToken)
    {
        return Task.FromResult(Result<string>.Fail());
    }

    public Task SetUserChatPromptAsync(long chatId, long userId, string? systemPrompt, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task ResetUserChatPromptAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<Result<string>> GetUserChatPromptAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        return Task.FromResult(UserPrompt is null ? Result<string>.Fail() : Result<string>.Success(UserPrompt));
    }
}

internal sealed class FakeTools : IMcpToolsProvider
{
    public IReadOnlyCollection<McpClientTool> GetTools()
    {
        return [];
    }
}

internal sealed class FakePreparer : IMediaPreparer
{
    public Dictionary<string, PreparedMedia> Prepared { get; } = new(StringComparer.Ordinal);

    public List<DbChatMessageMedia> Requested { get; } = [];

    public Task<Result<PreparedMedia>> PrepareAsync(DbChatMessageMedia media, CancellationToken cancellationToken)
    {
        Requested.Add(media);
        var key = media.DownloadFileId ?? media.ThumbnailFileId ?? string.Empty;
        return Task.FromResult(Prepared.TryGetValue(key, out var prepared)
            ? Result<PreparedMedia>.Success(prepared)
            : Result<PreparedMedia>.Fail());
    }

    public Task<MediaOperationResult<PreparedMedia>> PrepareAsync(
        DbChatMessageMedia media,
        MediaPreparationSource source,
        CancellationToken cancellationToken)
    {
        Requested.Add(media);
        var key = source is MediaPreparationSource.ThumbnailOnly
            ? media.ThumbnailFileId ?? string.Empty
            : media.DownloadFileId ?? media.ThumbnailFileId ?? string.Empty;
        return Task.FromResult(Prepared.TryGetValue(key, out var prepared)
            ? MediaOperationResult<PreparedMedia>.Success(prepared)
            : MediaOperationResult<PreparedMedia>.PermanentFailure());
    }
}

internal sealed class FakeGroupTracker : IMediaGroupTracker
{
    public void Register(long chatId, string mediaGroupId)
    {
    }

    public Task WaitForSettleAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public bool TryBeginLlmRequest(long chatId, string mediaGroupId)
    {
        return true;
    }
}

internal sealed class FakeTyping : ITypingStatusService
{
    public int Started { get; private set; }

    public int Stopped { get; private set; }

    public TypingScope StartTyping(long chatId, int? messageThreadId = null)
    {
        Started++;
        // Конструктор области внутренний: в тестах её создаём через reflection
        var constructor = typeof(TypingScope)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(static x => x.GetParameters() is [{ ParameterType: var type }] && type == typeof(Action));
        return (TypingScope) constructor.Invoke([new Action(() => Stopped++)]);
    }
}

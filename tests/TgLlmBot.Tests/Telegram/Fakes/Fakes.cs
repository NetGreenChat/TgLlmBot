using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Telegram.Bot.Types;
using TgLlmBot.Commands.ChatWithLlm;
using TgLlmBot.Commands.ChatWithLlm.Queues;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Models;
using TgLlmBot.Services.DataAccess.KickedUsers;
using TgLlmBot.Services.DataAccess.Limits;
using TgLlmBot.Services.DataAccess.SystemPrompts;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Telegram.Fakes;

internal sealed class FakeLifetime : IHostApplicationLifetime, IDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    public CancellationToken ApplicationStarted => CancellationToken.None;

    public CancellationToken ApplicationStopping => _stopping.Token;

    public CancellationToken ApplicationStopped => CancellationToken.None;

    public void StopApplication()
    {
        _stopping.Cancel();
    }

    public void Dispose()
    {
        _stopping.Dispose();
    }
}

/// <summary>
///     Хранилище истории, которое только записывает сохранённые сообщения.
/// </summary>
internal sealed class RecordingMessageStorage : ITelegramMessageStorage
{
    public ConcurrentQueue<Message> Stored { get; } = new();

    /// <summary>
    ///     Если задано - сохранение падает с этим исключением.
    /// </summary>
    public Exception? FailWith { get; set; }

    /// <summary>
    ///     Падать только на первом сохранении.
    /// </summary>
    public bool FailOnce { get; set; }

    /// <summary>
    ///     Состояние вложений, с которым «сохраняются» сообщения; по умолчанию - как у нового сообщения.
    /// </summary>
    public Func<DbChatMessageMedia, DbMediaRecognitionStatus>? MediaStatus { get; set; }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, CancellationToken cancellationToken)
    {
        return StoreMessageAsync(message, self, AppliedCustomPrompt.None, cancellationToken);
    }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, AppliedCustomPrompt customPrompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(self);
        if (FailWith is { } failure)
        {
            if (FailOnce)
            {
                FailWith = null;
            }

            throw failure;
        }

        Stored.Enqueue(message);
        var stored = new DbChatMessage(
            message.MessageId,
            message.Chat.Id,
            message.MessageThreadId,
            message.ReplyToMessage?.MessageId,
            null,
            message.Date,
            message.From?.Id,
            message.From?.Username,
            message.From?.FirstName,
            message.From?.LastName,
            message.Text,
            message.Caption,
            message.From?.Id == self.Id,
            message.MediaGroupId,
            DbCustomPromptScope.None,
            null);
        foreach (var media in TelegramMessageMediaExtractor.Extract(message))
        {
            if (MediaStatus is not null)
            {
                media.Status = MediaStatus(media);
            }

            stored.Media.Add(media);
        }

        return Task.FromResult(stored);
    }

    public Task<DbChatMessage[]> SelectContextMessagesAsync(Message message, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectContextMessagesBeforeAsync(long chatId, int messageId, DateTime date, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectThreadMessagesAsync(long chatId, int threadId, int beforeMessageId, int limit, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage?> SelectMessageAsync(long chatId, int messageId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage?> SelectMessageByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectMessagesAsync(long chatId, IReadOnlyCollection<int> messageIds, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectMediaGroupMessagesAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectMessagesWithUnfinishedMediaAsync(IReadOnlyCollection<long> chatIds, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<int> RegisterMediaAttemptAsync(Guid mediaId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    /// <summary>
    ///     Вложения, которым записывали состояние и описание.
    /// </summary>
    public ConcurrentQueue<DbChatMessageMedia> UpdatedMedia { get; } = new();

    /// <summary>
    ///     Если задано - запись описаний вложений падает с этим исключением.
    /// </summary>
    public Exception? FailUpdateWith { get; set; }

    public Task UpdateMediaAsync(DbChatMessageMedia[] media, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (FailUpdateWith is { } failure)
        {
            throw failure;
        }

        foreach (var item in media)
        {
            UpdatedMedia.Enqueue(item);
        }

        return Task.CompletedTask;
    }
}

internal sealed class FakeSystemPrompts : ISystemPromptService
{
    public ConcurrentQueue<string> Calls { get; } = new();

    public string? ChatPrompt { get; set; }

    public string? PersonalPrompt { get; set; }

    public Task SetChatPromptAsync(long chatId, string? systemPrompt, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"SetChatPrompt({chatId}, [{systemPrompt}])");
        ChatPrompt = systemPrompt;
        return Task.CompletedTask;
    }

    public Task ResetChatPromptAsync(long chatId, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"ResetChatPrompt({chatId})");
        ChatPrompt = null;
        return Task.CompletedTask;
    }

    public Task<Result<string>> GetChatPromptAsync(long chatId, CancellationToken cancellationToken)
    {
        return Task.FromResult(string.IsNullOrWhiteSpace(ChatPrompt) ? Result<string>.Fail() : Result<string>.Success(ChatPrompt));
    }

    public Task SetUserChatPromptAsync(long chatId, long userId, string? systemPrompt, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"SetUserChatPrompt({chatId}, {userId}, [{systemPrompt}])");
        PersonalPrompt = systemPrompt;
        return Task.CompletedTask;
    }

    public Task ResetUserChatPromptAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"ResetUserChatPrompt({chatId}, {userId})");
        PersonalPrompt = null;
        return Task.CompletedTask;
    }

    public Task<Result<string>> GetUserChatPromptAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        return Task.FromResult(string.IsNullOrWhiteSpace(PersonalPrompt) ? Result<string>.Fail() : Result<string>.Success(PersonalPrompt));
    }
}

internal sealed class FakeLimits : ILlmLimitsService
{
    public ConcurrentQueue<string> Calls { get; } = new();

    public Task<LlmUsageReservation?> TryConsumeAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task RefundAsync(LlmUsageReservation reservation, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task SetDailyLimitsAsync(long chatId, long userId, int limit, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"SetDailyLimits({chatId}, {userId}, {limit})");
        return Task.CompletedTask;
    }

    public Task SetChatDailyLimitAsync(long chatId, int limit, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"SetChatDailyLimit({chatId}, {limit})");
        return Task.CompletedTask;
    }

    public Task RemoveDailyLimitAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"RemoveDailyLimit({chatId}, {userId})");
        return Task.CompletedTask;
    }

    public Task RemoveChatDailyLimitAsync(long chatId, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"RemoveChatDailyLimit({chatId})");
        return Task.CompletedTask;
    }
}

internal sealed class FakeKickedUsers : ITelegramKickedUsersStorage
{
    public ConcurrentQueue<string> Calls { get; } = new();

    public Exception? FailWith { get; set; }

    public Task StoreKickedUserAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        Calls.Enqueue($"Store({chatId}, {userId})");
        return Task.CompletedTask;
    }

    public Task RemoveKickedUserAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"Remove({chatId}, {userId})");
        return Task.CompletedTask;
    }
}

internal sealed class FakeLlmRequestQueues : ILlmRequestQueues
{
    public ConcurrentQueue<ChatWithLlmCommand> Enqueued { get; } = new();

    public IReadOnlyDictionary<long, ChannelReader<ChatWithLlmCommand>> Readers => throw new NotSupportedException();

    public bool TryEnqueue(long chatId, ChatWithLlmCommand command)
    {
        Enqueued.Enqueue(command);
        return true;
    }

    public void Complete()
    {
    }
}

internal sealed class FakeMediaRecognitionQueues : IMediaRecognitionQueues
{
    public ConcurrentQueue<MediaRecognitionJob> Enqueued { get; } = new();

    public IReadOnlyDictionary<long, ChannelReader<MediaRecognitionJob>> Readers => throw new NotSupportedException();

    public bool TryEnqueue(long chatId, MediaRecognitionJob job)
    {
        Enqueued.Enqueue(job);
        return true;
    }

    public void Complete()
    {
    }
}

internal sealed class FakeMediaGroupTracker : IMediaGroupTracker
{
    private readonly ConcurrentDictionary<(long, string), byte> _started = new();

    public ConcurrentQueue<string> Registered { get; } = new();

    public void Register(long chatId, string mediaGroupId)
    {
        Registered.Enqueue(mediaGroupId);
    }

    public Task WaitForSettleAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public bool TryBeginLlmRequest(long chatId, string mediaGroupId)
    {
        return _started.TryAdd((chatId, mediaGroupId), 0);
    }
}

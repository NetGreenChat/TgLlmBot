using Telegram.Bot.Types;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Llm.Fakes;

/// <summary>
///     История чата в памяти с теми же правилами выборки, что и у настоящего хранилища.
/// </summary>
internal sealed class FakeMessageStorage : ITelegramMessageStorage
{
    public List<DbChatMessage> History { get; } = [];

    public List<(Message Message, AppliedCustomPrompt CustomPrompt)> Stored { get; } = [];

    /// <summary>
    ///     Исключение, которым ответит сохранение, или <see langword="null" />.
    /// </summary>
    public Func<Message, Exception?>? FailStore { get; set; }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, CancellationToken cancellationToken)
    {
        return StoreMessageAsync(message, self, AppliedCustomPrompt.None, cancellationToken);
    }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, AppliedCustomPrompt customPrompt, CancellationToken cancellationToken)
    {
        var failure = FailStore?.Invoke(message);
        if (failure is not null)
        {
            throw failure;
        }

        Stored.Add((message, customPrompt));
        var row = new DbChatMessage(
            message.Id,
            message.Chat.Id,
            message.MessageThreadId,
            message.ReplyToMessage?.Id,
            message.Quote?.Text,
            message.Date,
            message.From?.Id,
            message.From?.Username,
            message.From?.FirstName,
            message.From?.LastName,
            message.Text,
            message.Caption,
            message.From?.Id == self.Id,
            message.MediaGroupId,
            customPrompt.Scope,
            customPrompt.UserId)
        {
            Id = Guid.NewGuid(),
            EphemeralMessageId = message.EphemeralMessageId,
            EphemeralReceiverUserId = message.ReceiverUser?.Id
        };
        // Вложения - как у настоящего хранилища, с идентификаторами "из базы"
        foreach (var media in TelegramMessageMediaExtractor.Extract(message))
        {
            media.Id = Guid.NewGuid();
            media.ChatMessageId = row.Id;
            row.Media.Add(media);
        }

        History.Add(row);
        return Task.FromResult(row);
    }

    /// <summary>
    ///     Сколько последних сообщений попадает в окно истории (у настоящего хранилища - 200).
    /// </summary>
    public int ContextWindow { get; set; } = 200;

    /// <summary>
    ///     С какого сообщения начинается окно истории, если его начало стоит на месте, - как у
    ///     настоящего хранилища между двумя переездами.
    /// </summary>
    public int? WindowStart { get; set; }

    public Task<DbChatMessage[]> SelectContextMessagesAsync(Message message, CancellationToken cancellationToken)
    {
        var rows = History
            .Where(x => x.ChatId == message.Chat.Id)
            .Where(x => x.Date < message.Date || (x.Date == message.Date && x.MessageId != 0 && x.MessageId < message.Id))
            .Where(x => WindowStart is null || x.MessageId >= WindowStart)
            .OrderByDescending(static x => x.Date)
            .ThenByDescending(static x => x.MessageId)
            .Take(ContextWindow)
            .OrderBy(static x => x.Date)
            .ThenBy(static x => x.MessageId)
            .ToArray();
        return Task.FromResult(rows);
    }

    public Task<DbChatMessage[]> SelectContextMessagesBeforeAsync(long chatId, int messageId, DateTime date, CancellationToken cancellationToken)
    {
        return Task.FromResult(Array.Empty<DbChatMessage>());
    }

    public Task<DbChatMessage[]> SelectThreadMessagesAsync(long chatId, int threadId, int beforeMessageId, int limit, CancellationToken cancellationToken)
    {
        var rows = History
            .Where(x => x.ChatId == chatId && x.MessageId != 0 && x.MessageId < beforeMessageId)
            .Where(x => x.MessageThreadId == threadId || x.MessageId == threadId)
            .OrderByDescending(static x => x.MessageId)
            .Take(limit)
            .OrderBy(static x => x.Date)
            .ThenBy(static x => x.MessageId)
            .ToArray();
        return Task.FromResult(rows);
    }

    public Task<DbChatMessage?> SelectMessageAsync(long chatId, int messageId, CancellationToken cancellationToken)
    {
        return Task.FromResult(messageId == 0 ? null : History.LastOrDefault(x => x.ChatId == chatId && x.MessageId == messageId));
    }

    public Task<DbChatMessage?> SelectMessageByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult(History.FirstOrDefault(x => x.Id == id));
    }

    public Task<DbChatMessage[]> SelectMessagesAsync(long chatId, IReadOnlyCollection<int> messageIds, CancellationToken cancellationToken)
    {
        SelectedMessageIds.Add(messageIds.ToArray());
        return Task.FromResult(History.Where(x => x.ChatId == chatId && x.MessageId != 0 && messageIds.Contains(x.MessageId)).ToArray());
    }

    /// <summary>
    ///     С какими id догружали сообщения ради цитат и корня ветки.
    /// </summary>
    public List<int[]> SelectedMessageIds { get; } = [];

    public Task<DbChatMessage[]> SelectMediaGroupMessagesAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        return Task.FromResult(History.Where(x => x.ChatId == chatId && x.MediaGroupId == mediaGroupId).OrderBy(static x => x.MessageId).ToArray());
    }

    public Task<DbChatMessage[]> SelectMessagesWithUnfinishedMediaAsync(IReadOnlyCollection<long> chatIds, CancellationToken cancellationToken)
    {
        return Task.FromResult(Array.Empty<DbChatMessage>());
    }

    public Task<int> RegisterMediaAttemptAsync(Guid mediaId, CancellationToken cancellationToken)
    {
        return Task.FromResult(1);
    }

    /// <summary>
    ///     Что записывали вложениям: идентификатор, состояние и описание.
    /// </summary>
    public List<(Guid Id, DbMediaRecognitionStatus Status, string? ShortDescription)> UpdatedMedia { get; } = [];

    public Task UpdateMediaAsync(DbChatMessageMedia[] media, CancellationToken cancellationToken)
    {
        foreach (var item in media)
        {
            UpdatedMedia.Add((item.Id, item.Status, item.ShortDescription));
            foreach (var stored in History.SelectMany(static x => x.Media).Where(x => x.Id == item.Id && x.Id != Guid.Empty))
            {
                stored.Status = item.Status;
                stored.ShortDescription = item.ShortDescription;
            }
        }

        return Task.CompletedTask;
    }
}

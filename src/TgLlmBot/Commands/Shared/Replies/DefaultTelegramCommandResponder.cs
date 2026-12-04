using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.SelfInformation;

namespace TgLlmBot.Commands.Shared.Replies;

public sealed partial class DefaultTelegramCommandResponder : ITelegramCommandResponder
{
    private readonly ITelegramBotClient _bot;
    private readonly ILogger<DefaultTelegramCommandResponder> _logger;
    private readonly ITelegramSelfInformation _self;
    private readonly ITelegramMessageStorage _storage;

    public DefaultTelegramCommandResponder(
        ITelegramBotClient bot,
        ITelegramMessageStorage storage,
        ITelegramSelfInformation self,
        ILogger<DefaultTelegramCommandResponder> logger)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(logger);
        _bot = bot;
        _storage = storage;
        _self = self;
        _logger = logger;
    }

    public async Task<Message> ReplyAsync(
        Message request,
        string text,
        ParseMode parseMode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(text);
        cancellationToken.ThrowIfCancellationRequested();
        var response = await _bot.SendMessage(
            request.Chat,
            text,
            parseMode,
            CreateReplyParameters(request),
            messageThreadId: GetForumTopicId(request),
            cancellationToken: cancellationToken);
        await StoreAsync(response, cancellationToken);
        return response;
    }

    public async Task<Message> ReplyWithPhotoAsync(
        Message request,
        EmbeddedImage photo,
        string? caption,
        ParseMode parseMode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(photo);
        cancellationToken.ThrowIfCancellationRequested();
        Message response;
        await using (var stream = photo.OpenRead())
        {
            response = await _bot.SendPhoto(
                request.Chat,
                new InputFileStream(stream, photo.FileName),
                caption,
                parseMode,
                CreateReplyParameters(request),
                messageThreadId: GetForumTopicId(request),
                cancellationToken: cancellationToken);
        }

        var stored = await StoreAsync(response, cancellationToken);
        if (stored is not null)
        {
            await DescribePhotoAsync(stored, photo, cancellationToken);
        }

        return response;
    }

    private static ReplyParameters CreateReplyParameters(Message request)
    {
        return new()
        {
            MessageId = request.MessageId,
            // Сообщение с командой могли удалить, пока шёл ответ: тогда отвечаем просто в чат
            AllowSendingWithoutReply = true
        };
    }

    /// <summary>
    ///     Тема форума, в которой написано сообщение. В обычном чате <see cref="Message.MessageThreadId" /> -
    ///     ветка реплаев: Telegram сам кладёт ответ куда надо, а передавать её как тему нельзя.
    /// </summary>
    private static int? GetForumTopicId(Message request)
    {
        return request.IsTopicMessage ? request.MessageThreadId : null;
    }

    /// <summary>
    ///     Сохраняет ответ в историю. Сбой - только в лог: ответ уже у пользователя.
    /// </summary>
    /// <returns>Сохранённая строка истории или <see langword="null" />, если сохранить не удалось.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task<DbChatMessage?> StoreAsync(Message response, CancellationToken cancellationToken)
    {
        try
        {
            return await _storage.StoreMessageAsync(response, _self.GetSelf(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.ReplyNotStored(_logger, response.Chat.Id, response.MessageId, ex);
            return null;
        }
    }

    /// <summary>
    ///     Записывает в историю готовое описание встроенной картинки: в vision-модель она не пойдёт.
    ///     Сбой - только в лог: тогда картинку опишет фоновое распознавание.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task DescribePhotoAsync(DbChatMessage stored, EmbeddedImage photo, CancellationToken cancellationToken)
    {
        try
        {
            await _storage.DescribeMediaAsync(stored, photo.Description, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.PhotoDescriptionNotStored(_logger, stored.ChatId, stored.MessageId, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Command reply {MessageId} in chat {ChatId} was sent but not stored in history")]
        public static partial void ReplyNotStored(ILogger logger, long chatId, int messageId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to store the known description of the photo in command reply {MessageId} in chat {ChatId}, it will be recognized in the background")]
        public static partial void PhotoDescriptionNotStored(ILogger logger, long chatId, int messageId, Exception exception);
    }
}

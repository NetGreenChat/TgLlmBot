using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Services.DataAccess.TelegramMessages;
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
        byte[] photo,
        string fileName,
        string? caption,
        ParseMode parseMode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        cancellationToken.ThrowIfCancellationRequested();
        Message response;
        await using (var stream = new MemoryStream(photo, false))
        {
            response = await _bot.SendPhoto(
                request.Chat,
                new InputFileStream(stream, fileName),
                caption,
                parseMode,
                CreateReplyParameters(request),
                messageThreadId: GetForumTopicId(request),
                cancellationToken: cancellationToken);
        }

        await StoreAsync(response, cancellationToken);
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

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task StoreAsync(Message response, CancellationToken cancellationToken)
    {
        try
        {
            await _storage.StoreMessageAsync(response, _self.GetSelf(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.ReplyNotStored(_logger, response.Chat.Id, response.MessageId, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Command reply {MessageId} in chat {ChatId} was sent but not stored in history")]
        public static partial void ReplyNotStored(ILogger logger, long chatId, int messageId, Exception exception);
    }
}

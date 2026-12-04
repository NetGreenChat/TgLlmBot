using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.Services.DataAccess.KickedUsers;

namespace TgLlmBot.Services.Telegram.RequestHandler;

public sealed partial class DefaultTelegramRequestHandler : ITelegramRequestHandler
{
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly ITelegramCommandDispatcher _commandDispatcher;
    private readonly ITelegramKickedUsersStorage _kickedUsersStorage;
    private readonly ILogger<DefaultTelegramRequestHandler> _logger;
    private readonly DefaultTelegramRequestHandlerOptions _options;
    private readonly TimeProvider _timeProvider;

    public DefaultTelegramRequestHandler(
        DefaultTelegramRequestHandlerOptions options,
        ITelegramCommandDispatcher commandDispatcher,
        IHostApplicationLifetime applicationLifetime,
        ITelegramKickedUsersStorage kickedUsersStorage,
        TimeProvider timeProvider,
        ILogger<DefaultTelegramRequestHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commandDispatcher);
        ArgumentNullException.ThrowIfNull(applicationLifetime);
        ArgumentNullException.ThrowIfNull(kickedUsersStorage);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _commandDispatcher = commandDispatcher;
        _applicationLifetime = applicationLifetime;
        _kickedUsersStorage = kickedUsersStorage;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task OnMessageAsync(Message message, UpdateType type)
    {
        ArgumentNullException.ThrowIfNull(message);
        var cancellationToken = _applicationLifetime.ApplicationStopping;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Посты каналов и бизнес-сообщения бот не обрабатывает
        if (type is not (UpdateType.Message or UpdateType.EditedMessage))
        {
            return;
        }

        var isMessageTooOld = message.Date < _options.SkipMessagesOlderThan;
        if (!_options.AllowedChatIds.Contains(message.Chat.Id))
        {
            // Старые сообщения не логируем: после рестарта Telegram переотдаёт накопившийся бэклог,
            // и лог залило бы варнингами о давно случившихся попытках.
            if (!isMessageTooOld && type is UpdateType.Message)
            {
                LogUnauthorizedChatAccess(
                    _logger,
                    message.Chat.Id,
                    message.Chat.Type,
                    message.Chat.Title,
                    message.Chat.Username,
                    message.From?.Id,
                    message.From?.Username,
                    message.From?.FirstName,
                    message.From?.LastName,
                    message.MessageId);
            }

            return;
        }

        // В историю ложится всё. Отвечать - только на свежие новые сообщения: правку бот только
        // запоминает (иначе каждая правка запускала бы команду или запрос к LLM заново), а то, что
        // пришло, пока бот не работал, - запоминает, но не отвечает на давно отзвучавшее
        var mode = type is UpdateType.Message && !isMessageTooOld
            ? MessageDispatchMode.Respond
            : MessageDispatchMode.HistoryOnly;
        try
        {
            await _commandDispatcher.HandleMessageAsync(message, type, mode, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // остановка приложения
        }
        catch (Exception ex)
        {
            LogMessageHandlingException(_logger, message.Chat.Id, message.MessageId, ex);
        }
    }

    public async Task OnErrorAsync(Exception exception, HandleErrorSource source)
    {
        var cancellationToken = _applicationLifetime.ApplicationStopping;
        switch (source)
        {
            case HandleErrorSource.PollingError:
                if (!cancellationToken.IsCancellationRequested)
                {
                    LogPollingError(_logger, _options.PollingErrorDelay, exception);
                }

                // Паузу между неудачными getUpdates Telegram.Bot оставляет обработчику ошибок: без неё
                // цикл приёма крутится вхолостую. Отмена при остановке приложения выходит наружу -
                // на ней Telegram.Bot и завершает цикл приёма
                await Task.Delay(_options.PollingErrorDelay, _timeProvider, cancellationToken);
                break;
            case HandleErrorSource.FatalError:
                // Цикл приёма Telegram.Bot после такой ошибки уже не продолжается
                LogFatalReceivingError(_logger, exception);
                break;
            default:
                if (!cancellationToken.IsCancellationRequested)
                {
                    LogUpdateHandlingError(_logger, source, exception);
                }

                break;
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task OnUpdateAsync(Update update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var cancellationToken = _applicationLifetime.ApplicationStopping;
        if (cancellationToken.IsCancellationRequested || update.Type is not UpdateType.ChatMember || update.ChatMember is not { } chatMemberUpdate)
        {
            return;
        }

        var chatId = chatMemberUpdate.Chat.Id;
        if (!_options.AllowedChatIds.Contains(chatId))
        {
            LogChatMemberUpdateFromUnauthorizedChat(_logger, chatId);
            return;
        }

        var userId = chatMemberUpdate.NewChatMember.User.Id;
        try
        {
            if (chatMemberUpdate.NewChatMember.Status is ChatMemberStatus.Kicked)
            {
                await _kickedUsersStorage.StoreKickedUserAsync(chatId, userId, cancellationToken);
            }
            else if (chatMemberUpdate.OldChatMember.Status is ChatMemberStatus.Kicked)
            {
                await _kickedUsersStorage.RemoveKickedUserAsync(chatId, userId, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // остановка приложения
        }
        catch (Exception ex)
        {
            // Исключение не должно выйти наружу: из обработчика апдейта оно останавливает цикл приёма
            LogChatMemberUpdateHandlingException(_logger, chatId, userId, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unauthorized access: chat is not in the allow list. "
                                                       + "ChatId: {ChatId}, ChatType: {ChatType}, ChatTitle: {ChatTitle}, ChatUsername: {ChatUsername}, "
                                                       + "FromUserId: {FromUserId}, FromUsername: {FromUsername}, FromFirstName: {FromFirstName}, FromLastName: {FromLastName}, "
                                                       + "MessageId: {MessageId}")]
    private static partial void LogUnauthorizedChatAccess(
        ILogger logger,
        long chatId,
        ChatType chatType,
        string? chatTitle,
        string? chatUsername,
        long? fromUserId,
        string? fromUsername,
        string? fromFirstName,
        string? fromLastName,
        int messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Telegram polling failed, next attempt in {Delay}")]
    private static partial void LogPollingError(ILogger logger, TimeSpan delay, Exception exception);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Telegram updates receiving stopped after a fatal error")]
    private static partial void LogFatalReceivingError(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Telegram error handling. Error source: {ErrorSource}")]
    private static partial void LogUpdateHandlingError(ILogger logger, HandleErrorSource errorSource, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Got exception during handling of message {MessageId} in chat {ChatId}")]
    private static partial void LogMessageHandlingException(ILogger logger, long chatId, int messageId, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped chat member update: chat {ChatId} is not in the allow list")]
    private static partial void LogChatMemberUpdateFromUnauthorizedChat(ILogger logger, long chatId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Got exception during handling of chat member update for user {UserId} in chat {ChatId}")]
    private static partial void LogChatMemberUpdateHandlingException(ILogger logger, long chatId, long userId, Exception exception);
}

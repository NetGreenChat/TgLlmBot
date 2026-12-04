using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Addressing;
using TgLlmBot.CommandDispatcher.Parsing;
using TgLlmBot.Commands.ChatWithLlm;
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
using TgLlmBot.Commands.ShowChatSystemPrompt;
using TgLlmBot.Commands.ShowPersonalSystemPrompt;
using TgLlmBot.Commands.Sticker;
using TgLlmBot.Commands.Usage;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Media;
using TgLlmBot.Services.Telegram.SelfInformation;

namespace TgLlmBot.CommandDispatcher;

public partial class DefaultTelegramCommandDispatcher : ITelegramCommandDispatcher
{
    /// <summary>
    ///     Содержательные сообщения, которые ложатся в историю чата. Служебные - вход и выход
    ///     участников, закреп, события тем форума и т.п. - в историю не попадают.
    /// </summary>
    /// <remarks>
    ///     Модели показываются только картинки, стикеры, гифки и видео; от остального в истории
    ///     остаётся описание по метаданным (см. <see cref="TelegramMessageMediaExtractor" />). Но
    ///     сохраняется всё: иначе модель не знает, что в чат вообще что-то присылали, а обращение
    ///     к боту в подписи к документу или голосовому терялось бы целиком.
    /// </remarks>
    private static readonly FrozenSet<MessageType> StoredMessageTypes = new[]
    {
        MessageType.Text,
        MessageType.Photo,
        // Вместе с живым фото Telegram присылает и обычное - его и сохраняем
        MessageType.LivePhoto,
        MessageType.Sticker,
        MessageType.Animation,
        MessageType.Video,
        MessageType.VideoNote,
        MessageType.Audio,
        MessageType.Voice,
        MessageType.Document,
        MessageType.Poll,
        MessageType.Location,
        MessageType.Venue,
        MessageType.Contact,
        MessageType.Dice,
        MessageType.Story,
        MessageType.Game,
        MessageType.Checklist,
        MessageType.Invoice,
        MessageType.PaidMedia
    }.ToFrozenSet();

    private readonly ChatWithLlmCommandHandler _chatWithLlm;

    /// <summary>
    ///     Таблица маршрутизации: имя команды - её обработчик.
    /// </summary>
    private readonly FrozenDictionary<string, Func<CommandRequest, CancellationToken, Task>> _commands;

    private readonly ILogger<DefaultTelegramCommandDispatcher> _logger;
    private readonly IMediaGroupTracker _mediaGroupTracker;
    private readonly IMediaRecognitionQueues _mediaRecognitionQueues;
    private readonly ITelegramMessageStorage _messageStorage;
    private readonly DefaultTelegramCommandDispatcherOptions _options;
    private readonly ITelegramSelfInformation _self;

    public DefaultTelegramCommandDispatcher(
        DefaultTelegramCommandDispatcherOptions options,
        ITelegramSelfInformation self,
        ITelegramMessageStorage messageStorage,
        DisplayHelpCommandHandler displayHelp,
        ChatWithLlmCommandHandler chatWithLlm,
        PingCommandHandler ping,
        RepoCommandHandler repo,
        ModelCommandHandler model,
        SetChatSystemPromptCommandHandler setChatSystemPrompt,
        ResetChatSystemPromptCommandHandler resetChatSystemPrompt,
        SetPersonalSystemPromptCommandHandler setPersonalSystemPrompt,
        ResetPersonalSystemPromptCommandHandler resetPersonalSystemPrompt,
        ShowChatSystemPromptCommandHandler showChatSystemPrompt,
        ShowPersonalSystemPromptCommandHandler showPersonalSystemPrompt,
        SetLimitCommandHandler setLimit,
        SetChatLimitCommandHandler setChatLimit,
        SendStickerCommandHandler stickerHandler,
        IMediaRecognitionQueues mediaRecognitionQueues,
        IMediaGroupTracker mediaGroupTracker,
        ILogger<DefaultTelegramCommandDispatcher> logger,
        UsageCommandHandler? usage = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(messageStorage);
        ArgumentNullException.ThrowIfNull(displayHelp);
        ArgumentNullException.ThrowIfNull(chatWithLlm);
        ArgumentNullException.ThrowIfNull(ping);
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(setChatSystemPrompt);
        ArgumentNullException.ThrowIfNull(resetChatSystemPrompt);
        ArgumentNullException.ThrowIfNull(setPersonalSystemPrompt);
        ArgumentNullException.ThrowIfNull(resetPersonalSystemPrompt);
        ArgumentNullException.ThrowIfNull(showChatSystemPrompt);
        ArgumentNullException.ThrowIfNull(showPersonalSystemPrompt);
        ArgumentNullException.ThrowIfNull(setLimit);
        ArgumentNullException.ThrowIfNull(setChatLimit);
        ArgumentNullException.ThrowIfNull(stickerHandler);
        ArgumentNullException.ThrowIfNull(mediaRecognitionQueues);
        ArgumentNullException.ThrowIfNull(mediaGroupTracker);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _self = self;
        _messageStorage = messageStorage;
        _chatWithLlm = chatWithLlm;
        _mediaRecognitionQueues = mediaRecognitionQueues;
        _mediaGroupTracker = mediaGroupTracker;
        _logger = logger;

        var commands = new Dictionary<string, Func<CommandRequest, CancellationToken, Task>>(StringComparer.OrdinalIgnoreCase)
        {
            [CommandNames.Help] = (x, ct) => displayHelp.HandleAsync(new(x.Message, x.Type), ct),
            [CommandNames.Ping] = (x, ct) => ping.HandleAsync(new(x.Message, x.Type), ct),
            [CommandNames.Repo] = (x, ct) => repo.HandleAsync(new(x.Message, x.Type), ct),
            [CommandNames.Model] = (x, ct) => model.HandleAsync(new(x.Message, x.Type), ct),
            [CommandNames.SetChatPrompt] = (x, ct) => setChatSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self, x.Arguments), ct),
            [CommandNames.ResetChatPrompt] = (x, ct) => resetChatSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self), ct),
            [CommandNames.ShowChatPrompt] = (x, ct) => showChatSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self), ct),
            [CommandNames.SetPersonalPrompt] = (x, ct) => setPersonalSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self, x.Arguments), ct),
            [CommandNames.ResetPersonalPrompt] = (x, ct) => resetPersonalSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self), ct),
            [CommandNames.ShowPersonalPrompt] = (x, ct) => showPersonalSystemPrompt.HandleAsync(new(x.Message, x.Type, x.Self), ct),
            [CommandNames.SetLimit] = (x, ct) => setLimit.HandleAsync(new(x.Message, x.Type, x.Self, x.Arguments), ct),
            [CommandNames.SetChatLimit] = (x, ct) => setChatLimit.HandleAsync(new(x.Message, x.Type, x.Self, x.Arguments), ct),
            [CommandNames.Sticker] = (x, ct) => stickerHandler.HandleAsync(new(x.Message, x.Type, x.Self, x.Arguments), ct)
        };
        // Статистика ключа есть только у платной LLM: без неё !usage - не команда, а обычное сообщение
        if (usage is not null)
        {
            commands.Add(CommandNames.Usage, (x, ct) => usage.HandleAsync(new(x.Message, x.Type), ct));
        }

        _commands = commands.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public async Task HandleMessageAsync(Message message, UpdateType type, MessageDispatchMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        if (!StoredMessageTypes.Contains(message.Type))
        {
            // Единственное место, где содержательное сообщение не попадает в историю. Без этой
            // строчки "бот не видит такие-то сообщения" не отличить от проблемы дальше по пути
            Log.MessageTypeNotSupported(_logger, message.Type, message.Chat.Id, message.MessageId);
            return;
        }

        var self = _self.GetSelf();
        var storedMessage = await _messageStorage.StoreMessageAsync(message, self, cancellationToken);
        var isBotOwnMessage = storedMessage.IsLlmReplyToMessage;
        var respond = mode is MessageDispatchMode.Respond && !isBotOwnMessage;

        // Регистрируем альбом даже без вложений: по этой отметке обработчик ответа понимает,
        // что пачка ещё едет, и не отвечает по половине картинок
        if (respond && !string.IsNullOrEmpty(storedMessage.MediaGroupId))
        {
            _mediaGroupTracker.Register(storedMessage.ChatId, storedMessage.MediaGroupId);
        }

        // Любое сообщение с вложениями ложится в историю: компактное описание готовит фоновый
        // воркер - оно нужно на будущее, когда вложение уйдёт из актуального контекста. Ответ
        // на сообщение при этом ничего не ждёт: свои вложения и вложения реплая уезжают в запрос
        // к модели сами по себе. Описывать есть что, только пока вложение не описано: у нового
        // сообщения это все вложения с файлом, а у правки - только заменённые (неизменившиеся
        // хранилище оставляет вместе с готовыми описаниями).
        if (!isBotOwnMessage && storedMessage.Media.Any(static m => m.Status is DbMediaRecognitionStatus.Pending && m.HasShowableFile))
        {
            // Постановка без блокировки: переполнение не смертельно, недоделанное подберёт подчистка
            var job = new MediaRecognitionJob(storedMessage);
            if (!_mediaRecognitionQueues.TryEnqueue(storedMessage.ChatId, job))
            {
                Log.MediaNotEnqueued(_logger, storedMessage.ChatId, storedMessage.MessageId);
            }
        }

        if (!respond)
        {
            return;
        }

        if (TelegramCommandParser.TryParse(message.Text, self.Username, out var parsedCommand)
            && _commands.TryGetValue(parsedCommand.Name, out var handleCommandAsync))
        {
            Log.HandlingCommand(_logger, parsedCommand.Name, message.Chat.Id, message.MessageId);
            await handleCommandAsync(new(message, type, self, parsedCommand.Arguments), cancellationToken);
            return;
        }

        var chatWithLlmCommand = TryCreateChatWithLlmCommand(message, type, self);
        if (chatWithLlmCommand is not null)
        {
            await _chatWithLlm.HandleAsync(chatWithLlmCommand, cancellationToken);
        }
    }

    /// <summary>
    ///     Собирает запрос к LLM, если сообщение адресовано боту и отвечать на него ещё не начали.
    /// </summary>
    private ChatWithLlmCommand? TryCreateChatWithLlmCommand(Message message, UpdateType type, User self)
    {
        if (!BotAddressing.IsAddressedToBot(message, self, _options.BotName))
        {
            return null;
        }

        // Альбом - это N отдельных сообщений, и условию "адресовано боту" удовлетворяет каждое из них.
        // Отвечаем один раз на всю пачку: подписи и вложения остальных частей обработчик соберёт сам
        if (!string.IsNullOrEmpty(message.MediaGroupId)
            && !_mediaGroupTracker.TryBeginLlmRequest(message.Chat.Id, message.MediaGroupId))
        {
            return null;
        }

        return new(message, type, self, message.Text ?? message.Caption);
    }

    /// <summary>
    ///     Разобранная команда вместе с сообщением, из которого её достали.
    /// </summary>
    private sealed record CommandRequest(Message Message, UpdateType Type, User Self, string Arguments);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Media recognition queue rejected attachments of message {MessageId} in chat {ChatId}")]
        public static partial void MediaNotEnqueued(ILogger logger, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped message {MessageId} in chat {ChatId}: {MessageType} is not a supported message type")]
        public static partial void MessageTypeNotSupported(ILogger logger, MessageType messageType, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Handling command {CommandName} from message {MessageId} in chat {ChatId}")]
        public static partial void HandlingCommand(ILogger logger, string commandName, long chatId, int messageId);
    }
}

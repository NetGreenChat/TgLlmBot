using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.Markdown;
using TgLlmBot.Utils;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

/// <summary>
///     Доставляет в чат то, что получилось у LLM-запроса: ответ (с нарезкой на части и запасным
///     путём обычным текстом), сообщение об ошибке или о превышении лимита.
/// </summary>
/// <remarks>
///     <para>
///         Ответ режется на части в MarkdownV2. Первая часть - реплай на сообщение пользователя,
///         каждая следующая - реплай на предыдущую часть: цепочка реплаев не рвётся, и ветка
///         разговора остаётся одной веткой. Перед каждой частью - пауза, чтобы не упереться в
///         лимиты Telegram API.
///     </para>
///     <para>
///         Если модель вызывала инструменты, ответ начинается с отметки об этом
///         (см. <see cref="ToolCallsMark" />). Она стоит отдельной строкой: на одной строке с ответом
///         она сломала бы список, цитату или блок кода, с которых ответ начинается.
///     </para>
///     <para>
///         Если Telegram отверг часть (не разобрал разметку, часть вышла длиннее лимита и т.п.),
///         уже отправленные части не повторяются: оставшиеся, начиная с отвергнутой, уходят обычным
///         текстом кусками не длиннее лимита. Сбой сохранения в историю на доставку не влияет -
///         только запись в лог: повторная отправка того, что пользователь уже получил, хуже дыры
///         в истории.
///     </para>
///     <para>
///         Если сообщение, на которое надо ответить, успели удалить, ответ тихо пропадает: ни
///         запасных путей, ни сообщения об ошибке.
///     </para>
/// </remarks>
public sealed partial class LlmResponseDelivery
{
    /// <summary>
    ///     Пауза перед каждой отправляемой частью - чтобы не упереться в лимиты Telegram API.
    /// </summary>
    public static readonly TimeSpan DefaultPartDelay = TimeSpan.FromMilliseconds(1000);

    /// <summary>
    ///     Длина части ответа в MarkdownV2, на которую режет конвертер.
    /// </summary>
    private const int MarkdownPartLength = 2000;

    private const string LimitExceededCaption = "❌ Превышен лимит сообщений";

    private readonly TelegramBotClient _bot;
    private readonly ILogger<LlmResponseDelivery> _logger;
    private readonly ITelegramMarkdownConverter _markdownConverter;
    private readonly TimeSpan _partDelay;
    private readonly ITelegramMessageStorage _storage;

    public LlmResponseDelivery(
        TelegramBotClient bot,
        ITelegramMarkdownConverter markdownConverter,
        ITelegramMessageStorage storage,
        ILogger<LlmResponseDelivery> logger)
        : this(bot, markdownConverter, storage, logger, DefaultPartDelay)
    {
    }

    /// <param name="bot">Клиент Telegram.</param>
    /// <param name="markdownConverter">Конвертер Markdown в MarkdownV2 с нарезкой на части.</param>
    /// <param name="storage">История чата - туда уходят отправленные сообщения.</param>
    /// <param name="logger">Логгер.</param>
    /// <param name="partDelay">Пауза перед каждой отправляемой частью.</param>
    public LlmResponseDelivery(
        TelegramBotClient bot,
        ITelegramMarkdownConverter markdownConverter,
        ITelegramMessageStorage storage,
        ILogger<LlmResponseDelivery> logger,
        TimeSpan partDelay)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(markdownConverter);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(partDelay, TimeSpan.Zero);
        _bot = bot;
        _markdownConverter = markdownConverter;
        _storage = storage;
        _logger = logger;
        _partDelay = partDelay;
    }

    /// <summary>
    ///     Отправляет ответ модели: частями в MarkdownV2, а если Telegram какую-то часть отверг -
    ///     её и все следующие обычным текстом.
    /// </summary>
    /// <param name="command">Команда с сообщением, на которое отвечаем.</param>
    /// <param name="answer">Ответ модели.</param>
    /// <param name="customPrompt">Разовая просьба, под которой писался ответ, - уходит в историю вместе с ним.</param>
    /// <param name="progress">Сколько сообщений уже дошло до чата - обновляется по ходу отправки.</param>
    /// <param name="cancellationToken">Токен отмены.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task DeliverAnswerAsync(
        ChatWithLlmCommand command,
        LlmAnswer answer,
        AppliedCustomPrompt customPrompt,
        LlmDeliveryProgress progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(customPrompt);
        ArgumentNullException.ThrowIfNull(progress);
        var mark = ToolCallsMark.Format(answer.ToolCalls);
        string[] parts;
        try
        {
            parts = _markdownConverter.ConvertToPartedTelegramMarkdown(answer.Text, MarkdownPartLength)
                .Select(static part => part.Trim())
                .Where(static part => part.Length > 0)
                .ToArray();
            if (parts.Length > 0 && mark.Length > 0)
            {
                parts[0] = PrependMark(_markdownConverter.ConvertToSolidTelegramMarkdown(mark), parts[0]);
            }
        }
        catch (Exception ex)
        {
            Log.MarkdownConversionFailed(_logger, ex);
            await SendPlainTextAsync(command, PrependMark(mark, answer.Text), customPrompt, progress, ReplyTarget.For(command), cancellationToken);
            return;
        }

        if (parts.Length is 0)
        {
            await SendPlainTextAsync(command, PrependMark(mark, answer.Text), customPrompt, progress, ReplyTarget.For(command), cancellationToken);
            return;
        }

        var target = ReplyTarget.For(command);
        for (var i = 0; i < parts.Length; i++)
        {
            await Task.Delay(_partDelay, cancellationToken);
            Message sent;
            try
            {
                sent = await _bot.SendMessage(
                    target.Chat,
                    parts[i],
                    ParseMode.MarkdownV2,
                    target.ReplyParameters,
                    messageThreadId: target.MessageThreadId,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (IsReplyTargetMissing(ex))
            {
                Log.ReplyTargetDeleted(_logger, target.Chat.Id, target.ReplyToMessageId);
                return;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Отправленное не повторяем: обычным текстом уходит только то, что ещё не дошло
                Log.MarkdownPartRejected(_logger, ex, i + 1, parts.Length);
                var remainder = string.Join(Environment.NewLine + Environment.NewLine, parts[i..].Select(TelegramPlainText.FromMarkdownV2));
                await SendPlainTextAsync(command, remainder, customPrompt, progress, target, cancellationToken);
                return;
            }

            progress.MarkSent();
            target = target.ReplyingTo(sent.MessageId);
            await StoreAsync(sent, command.Self, customPrompt, cancellationToken);
        }
    }

    /// <summary>
    ///     Отвечает текстом ошибки. Ответ остаётся в истории как реплика бота.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task SendErrorAsync(ChatWithLlmCommand command, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var message = string.IsNullOrWhiteSpace(text) ? "Не удалось получить ответ" : text.Trim();
        message = TextTruncation.Truncate(SurrogatePairSanitizer.SanitizeInvalidUtf16(message), TelegramPlainText.MessageMaxLength);
        var target = ReplyTarget.For(command);
        Message sent;
        try
        {
            sent = await _bot.SendMessage(
                target.Chat,
                message,
                ParseMode.None,
                target.ReplyParameters,
                messageThreadId: target.MessageThreadId,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (IsReplyTargetMissing(ex))
        {
            Log.ReplyTargetDeleted(_logger, target.Chat.Id, target.ReplyToMessageId);
            return;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log.ErrorMessageNotSent(_logger, ex, target.Chat.Id);
            return;
        }

        await StoreAsync(sent, command.Self, AppliedCustomPrompt.None, cancellationToken);
    }

    /// <summary>
    ///     Сообщает участнику, что его лимит обращений исчерпан, - эфемерным сообщением, которое
    ///     видит только он.
    /// </summary>
    /// <remarks>
    ///     Картинку отказа бот знает и сам: её описание сразу уходит в историю. Иначе каждый отказ
    ///     по лимиту стоил бы отдельного вызова vision-модели - и лимит не берёг бы видеокарту.
    /// </remarks>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task SendLimitExceededAsync(ChatWithLlmCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var from = command.Message.From;
        if (from is null)
        {
            return;
        }

        var image = EmbeddedResources.Stop;
        var target = ReplyTarget.For(command);
        Message sent;
        try
        {
            await using var photo = image.OpenRead();
            sent = await _bot.SendPhoto(
                target.Chat,
                new InputFileStream(photo, image.FileName),
                LimitExceededCaption,
                ParseMode.MarkdownV2,
                target.ReplyParameters,
                messageThreadId: target.MessageThreadId,
                ephemeralMessageParameters: new()
                {
                    ReceiverUserId = from.Id
                },
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (IsReplyTargetMissing(ex))
        {
            Log.ReplyTargetDeleted(_logger, target.Chat.Id, target.ReplyToMessageId);
            return;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log.LimitMessageNotSent(_logger, ex, target.Chat.Id);
            return;
        }

        // Эфемерное сообщение остаётся в истории: в транскрипте оно помечено как показанное одному участнику
        var stored = await StoreAsync(sent, command.Self, AppliedCustomPrompt.None, cancellationToken);
        if (stored is not null)
        {
            await DescribeImageAsync(stored, image, cancellationToken);
        }
    }

    /// <summary>
    ///     Отметка о вызовах инструментов отдельной строкой перед текстом. Без вызовов - просто текст.
    /// </summary>
    private static string PrependMark(string mark, string text)
    {
        return mark.Length is 0 ? text : $"{mark}\n{text}";
    }

    /// <summary>
    ///     Запасной путь: обычный текст, кусками не длиннее лимита Telegram.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task SendPlainTextAsync(
        ChatWithLlmCommand command,
        string text,
        AppliedCustomPrompt customPrompt,
        LlmDeliveryProgress progress,
        ReplyTarget target,
        CancellationToken cancellationToken)
    {
        var chunks = TelegramPlainText.Split(text);
        for (var i = 0; i < chunks.Count; i++)
        {
            await Task.Delay(_partDelay, cancellationToken);
            Message sent;
            try
            {
                sent = await _bot.SendMessage(
                    target.Chat,
                    chunks[i],
                    ParseMode.None,
                    target.ReplyParameters,
                    messageThreadId: target.MessageThreadId,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (IsReplyTargetMissing(ex))
            {
                Log.ReplyTargetDeleted(_logger, target.Chat.Id, target.ReplyToMessageId);
                return;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Обычный текст отвергнут тоже - дальше пробовать нечем
                Log.PlainTextPartRejected(_logger, ex, i + 1, chunks.Count);
                return;
            }

            progress.MarkSent();
            target = target.ReplyingTo(sent.MessageId);
            await StoreAsync(sent, command.Self, customPrompt, cancellationToken);
        }
    }

    /// <summary>
    ///     Сохраняет отправленное в историю. Сбой - только в лог: сообщение уже в чате, и повторять
    ///     отправку из-за базы нельзя.
    /// </summary>
    /// <returns>Сохранённая строка истории или <see langword="null" />, если сохранить не удалось.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task<DbChatMessage?> StoreAsync(Message sent, User self, AppliedCustomPrompt customPrompt, CancellationToken cancellationToken)
    {
        try
        {
            return await _storage.StoreMessageAsync(sent, self, customPrompt, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log.StoreFailed(_logger, ex, sent.Chat.Id, sent.MessageId);
            return null;
        }
    }

    /// <summary>
    ///     Записывает в историю готовое описание встроенной картинки: в vision-модель она не пойдёт.
    ///     Сбой - только в лог: тогда картинку опишет фоновое распознавание.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task DescribeImageAsync(DbChatMessage stored, EmbeddedImage image, CancellationToken cancellationToken)
    {
        try
        {
            await _storage.DescribeMediaAsync(stored, image.Description, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log.ImageDescriptionNotStored(_logger, ex, stored.ChatId);
        }
    }

    /// <summary>
    ///     Telegram не нашёл сообщение, на которое мы отвечаем: его удалили, пока модель думала.
    /// </summary>
    private static bool IsReplyTargetMissing(Exception exception)
    {
        return exception is ApiRequestException apiException
               && (apiException.Message.Contains("message to be replied not found", StringComparison.OrdinalIgnoreCase)
                   || apiException.Message.Contains("replied message not found", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Куда отправлять очередное сообщение: чат, тема форума и сообщение, на которое отвечаем.
    /// </summary>
    private sealed class ReplyTarget
    {
        private ReplyTarget(Chat chat, int? messageThreadId, int replyToMessageId)
        {
            Chat = chat;
            MessageThreadId = messageThreadId;
            ReplyToMessageId = replyToMessageId;
        }

        public Chat Chat { get; }

        /// <summary>
        ///     Тема форума. В обычной группе <see cref="Message.MessageThreadId" /> - это ветка реплаев,
        ///     а не тема: туда ответ попадает и так, реплаем, и передавать её Telegram не нужно.
        /// </summary>
        public int? MessageThreadId { get; }

        public int ReplyToMessageId { get; }

        public ReplyParameters ReplyParameters => new()
        {
            MessageId = ReplyToMessageId
        };

        public static ReplyTarget For(ChatWithLlmCommand command)
        {
            var message = command.Message;
            return new(message.Chat, message.IsTopicMessage ? message.MessageThreadId : null, message.MessageId);
        }

        /// <summary>
        ///     Следующая часть отвечает на только что отправленную: цепочка реплаев не рвётся.
        /// </summary>
        public ReplyTarget ReplyingTo(int messageId)
        {
            return new(Chat, MessageThreadId, messageId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to convert the LLM answer to Telegram MarkdownV2, sending it as plain text")]
        public static partial void MarkdownConversionFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram rejected MarkdownV2 part {Part} of {Parts}, sending the rest as plain text")]
        public static partial void MarkdownPartRejected(ILogger logger, Exception exception, int part, int parts);

        [LoggerMessage(Level = LogLevel.Error, Message = "Telegram rejected plain text part {Part} of {Parts}, the rest of the answer is lost")]
        public static partial void PlainTextPartRejected(ILogger logger, Exception exception, int part, int parts);

        [LoggerMessage(Level = LogLevel.Information, Message = "Message {MessageId} in chat {ChatId} to reply to was deleted, the answer is dropped")]
        public static partial void ReplyTargetDeleted(ILogger logger, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to store sent message {MessageId} of chat {ChatId} in the history")]
        public static partial void StoreFailed(ILogger logger, Exception exception, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to send an error message to chat {ChatId}")]
        public static partial void ErrorMessageNotSent(ILogger logger, Exception exception, long chatId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to send the limit exceeded message to chat {ChatId}")]
        public static partial void LimitMessageNotSent(ILogger logger, Exception exception, long chatId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to store the known description of the image sent to chat {ChatId}, it will be recognized in the background")]
        public static partial void ImageDescriptionNotStored(ILogger logger, Exception exception, long chatId);
    }
}

/// <summary>
///     Сколько сообщений ответа уже дошло до чата. Обновляется по ходу доставки, поэтому
///     вызывающий код знает это даже тогда, когда доставку прервали исключением.
/// </summary>
public sealed class LlmDeliveryProgress
{
    private int _sentMessages;

    public int SentMessages => Volatile.Read(ref _sentMessages);

    /// <summary>
    ///     Пользователь получил хотя бы часть ответа.
    /// </summary>
    public bool Delivered => SentMessages > 0;

    internal void MarkSent()
    {
        Interlocked.Increment(ref _sentMessages);
    }
}

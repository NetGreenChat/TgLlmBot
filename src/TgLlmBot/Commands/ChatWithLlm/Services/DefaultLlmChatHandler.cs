using System;
using System.ClientModel;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Types;
using TgLlmBot.Commands.Model;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.Limits;
using TgLlmBot.Services.DataAccess.SystemPrompts;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Mcp.Tools;
using TgLlmBot.Services.Media;
using TgLlmBot.Services.Telegram.TypingStatus;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

/// <summary>
///     Обрабатывает обращение к боту: собирает запрос к модели из истории чата, получает ответ
///     и доставляет его в чат.
/// </summary>
/// <remarks>
///     <para>
///         Обращение списывается из дневного лимита участника до запроса к модели. Если ответ
///         так и не дошёл до пользователя - модель упала, запрос отменили, отправка не удалась, -
///         обращение возвращается.
///     </para>
///     <para>
///         Всё время обработки ограничено: подготовка и запрос к модели вместе с вызовами
///         инструментов - одним дедлайном, доставка ответа - другим. Зависший сервер модели или
///         инструмент не держит чат дольше этого. Не уложились в дедлайн или в таймаут одного
///         HTTP-запроса к модели - пользователь получает ответ о таймауте, а не текст исключения.
///     </para>
/// </remarks>
public partial class DefaultLlmChatHandler : ILlmChatHandler
{
    /// <summary>
    ///     Дедлайн на подготовку запроса и ответ модели, включая все раунды вызова инструментов.
    /// </summary>
    private static readonly TimeSpan GenerationTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    ///     Дедлайн на доставку готового ответа в чат.
    /// </summary>
    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromMinutes(3);

    /// <summary>
    ///     Сколько ждать возврата обращения в лимит. Возврат идёт и при остановке приложения,
    ///     поэтому от токена отмены запроса он не зависит.
    /// </summary>
    private static readonly TimeSpan RefundTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Сколько сообщений ветки реплаев, выпавших из окна истории, догружать в контекст.
    /// </summary>
    private const int ThreadMessagesLimit = 30;

    /// <summary>
    ///     Бюджет в символах на ранние сообщения ветки реплаев (текст, подписи и описания вложений).
    /// </summary>
    private const int ThreadContextBudgetChars = 8000;

    /// <summary>
    ///     Сколько сообщений, на которые ссылаются реплаи истории, догружать ради цитат в строке
    ///     реплая. Нужны свежие: остальные реплаи получат пометку, что сообщения нет в истории.
    /// </summary>
    private const int QuotedMessagesLimit = 40;

    private const string TimeoutResponse = "⏱ Не дождался ответа от модели: запрос занял слишком много времени. Попробуй ещё раз.";

    private readonly LlmCapabilitiesConfiguration _capabilities;
    private readonly IChatClient _chatClient;
    private readonly LlmResponseDelivery _delivery;
    private readonly ILlmLimitsService _limits;
    private readonly ILogger<DefaultLlmChatHandler> _logger;
    private readonly IMediaGroupTracker _mediaGroupTracker;
    private readonly AIFunction _modelInfoTool;
    private readonly DefaultLlmChatHandlerOptions _options;
    private readonly IMediaPreparer _preparer;
    private readonly ITelegramMessageStorage _storage;
    private readonly ISystemPromptService _systemPrompt;
    private readonly TimeProvider _timeProvider;
    private readonly IMcpToolsProvider _tools;
    private readonly ITypingStatusService _typingStatusService;

    public DefaultLlmChatHandler(
        DefaultLlmChatHandlerOptions options,
        TimeProvider timeProvider,
        IChatClient chatClient,
        LlmCapabilitiesConfiguration capabilities,
        [FromKeyedServices(ModelInfoFormatter.ToolServiceKey)]
        AIFunction modelInfoTool,
        IMediaPreparer preparer,
        IMediaGroupTracker mediaGroupTracker,
        ISystemPromptService systemPrompt,
        ITelegramMessageStorage storage,
        IMcpToolsProvider tools,
        ITypingStatusService typingStatusService,
        ILlmLimitsService limits,
        LlmResponseDelivery delivery,
        ILogger<DefaultLlmChatHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(modelInfoTool);
        ArgumentNullException.ThrowIfNull(preparer);
        ArgumentNullException.ThrowIfNull(mediaGroupTracker);
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(typingStatusService);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _timeProvider = timeProvider;
        _chatClient = chatClient;
        _capabilities = capabilities;
        _modelInfoTool = modelInfoTool;
        _preparer = preparer;
        _mediaGroupTracker = mediaGroupTracker;
        _systemPrompt = systemPrompt;
        _storage = storage;
        _tools = tools;
        _typingStatusService = typingStatusService;
        _limits = limits;
        _delivery = delivery;
        _logger = logger;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task HandleCommandAsync(ChatWithLlmCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var message = command.Message;
        var chatId = message.Chat.Id;
        // Для темы форума «печатает» показывается в самой теме; в обычном чате thread не передаётся
        var typing = _typingStatusService.StartTyping(message);
        var progress = new LlmDeliveryProgress();
        LlmUsageReservation? reservation = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(GenerationTimeout);
        try
        {
            Log.ProcessingLlmRequest(_logger, message.From?.Username, message.From?.Id);
            if (message.From?.Id is { } userId)
            {
                reservation = await _limits.TryConsumeAsync(chatId, userId, cancellationToken);
                if (reservation is null)
                {
                    typing.Stop();
                    await _delivery.SendLimitExceededAsync(command, cancellationToken);
                    return;
                }
            }

            var request = await BuildRequestAsync(command, deadline.Token);
            var answer = await GenerateAnswerAsync(command, request, deadline.Token);
            typing.Stop();
            // Доставка получает свой дедлайн: время, потраченное моделью, у неё не отнимается
            deadline.CancelAfter(DeliveryTimeout);
            await _delivery.DeliverAnswerAsync(command, answer, request.CustomPrompt, progress, deadline.Token);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            // Приложение останавливается: ни запасных путей, ни текста ошибки - выйти как можно быстрее
            Log.RequestAbortedByShutdown(_logger, chatId);
            if (ex is OperationCanceledException)
            {
                throw;
            }

            throw new OperationCanceledException("The LLM request was aborted because the application is stopping.", ex, cancellationToken);
        }
        catch (Exception ex) when (deadline.IsCancellationRequested || IsRequestTimeout(ex))
        {
            if (deadline.IsCancellationRequested)
            {
                Log.RequestTimedOut(_logger, ex, chatId);
            }
            else
            {
                Log.LlmHttpRequestTimedOut(_logger, ex, chatId);
            }

            if (!progress.Delivered)
            {
                typing.Stop();
                await _delivery.SendErrorAsync(command, TimeoutResponse, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            Log.LlmInvocationOrImageProcessingFailed(_logger, ex);
            if (!progress.Delivered)
            {
                typing.Stop();
                await _delivery.SendErrorAsync(command, ex.Message, cancellationToken);
            }
        }
        finally
        {
            typing.Stop();
            if (reservation is not null && !progress.Delivered)
            {
                await RefundAsync(reservation);
            }
        }
    }

    /// <summary>
    ///     Отмена, которой не просили ни остановка приложения, ни дедлайн обработчика: так клиент
    ///     модели сообщает, что один HTTP-запрос к ней не уложился в свой таймаут
    ///     (<c>NetworkTimeout</c> клиента или <see cref="System.Net.Http.HttpClient.Timeout" />).
    /// </summary>
    /// <remarks>
    ///     Если таймауту предшествовала неудачная попытка (сервер модели перезапускался), политика
    ///     повторов отдаёт обе ошибки вместе - в <see cref="AggregateException" />. Таймаут не
    ///     повторяется, поэтому в такой связке он всегда последний.
    /// </remarks>
    private static bool IsRequestTimeout(Exception exception)
    {
        return exception switch
        {
            OperationCanceledException or TimeoutException => true,
            AggregateException aggregate => aggregate.Flatten().InnerExceptions.Any(static x => x is OperationCanceledException or TimeoutException),
            _ => false
        };
    }

    /// <summary>
    ///     Возвращает обращение в дневной лимит: ответа пользователь так и не получил.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task RefundAsync(LlmUsageReservation reservation)
    {
        using var timeout = new CancellationTokenSource(RefundTimeout);
        try
        {
            await _limits.RefundAsync(reservation, timeout.Token);
            Log.QuotaRefunded(_logger, reservation.ChatId, reservation.UserId);
        }
        catch (Exception ex)
        {
            Log.QuotaRefundFailed(_logger, ex, reservation.ChatId, reservation.UserId);
        }
    }

    /// <summary>
    ///     Получает ответ модели. Если сервер модели отказался принять приложенные вложения
    ///     (например, видео, которое он не смог декодировать), запрос повторяется без них -
    ///     сначала без видео, потом без вложений вовсе, - а вложения уходят текстовым описанием.
    /// </summary>
    /// <remarks>
    ///     Запрос, который просто не влез в лимит сервера модели (тело растёт с каждым раундом
    ///     tool-loop'а), повторяется так же, но сами вложения при этом исправны: они описываются
    ///     как не поместившиеся в запрос, а не как те, что сервер не смог открыть.
    /// </remarks>
    private async Task<string> GenerateAnswerAsync(ChatWithLlmCommand command, LlmRequest request, CancellationToken cancellationToken)
    {
        var embedded = request.Embedded;
        var rejected = new List<EmbeddedMedia>();
        while (true)
        {
            var messages = RenderMessages(command, request, embedded, rejected);
            ChatResponse response;
            try
            {
                response = await _chatClient.GetResponseAsync(messages, CreateChatOptions(request.BanCjk), cancellationToken);
            }
            catch (ClientResultException ex) when (embedded.Count > 0 && IsRejectedRequest(ex))
            {
                var dropped = SelectMediaToDrop(embedded);
                embedded = embedded.Except(dropped).ToList();
                if (IsRequestTooLarge(ex))
                {
                    Log.EmbeddedMediaDroppedBySize(_logger, ex, ex.Status, dropped.Count, embedded.Count);
                }
                else
                {
                    rejected.AddRange(dropped);
                    Log.EmbeddedMediaRejected(_logger, ex, ex.Status, dropped.Count, embedded.Count);
                }

                continue;
            }

            if (response.FinishReason == ChatFinishReason.Length)
            {
                Log.ResponseTruncatedByLength(_logger, command.Message.Chat.Id);
            }

            return ExtractAnswer(response);
        }
    }

    /// <summary>
    ///     Отказ сервера модели принять запрос как есть: битое вложение, неподходящий формат,
    ///     слишком большое тело. Ошибки авторизации, лимитов и недоступности сюда не относятся -
    ///     без вложений они не исчезнут.
    /// </summary>
    private static bool IsRejectedRequest(ClientResultException exception)
    {
        return exception.Status is 400 or 413 or 415 or 422;
    }

    /// <summary>
    ///     Запрос не влез в лимиты сервера модели: по размеру тела (vLLM отвечает 400 «Failed to
    ///     buffer the request body: length limit exceeded») или по длине контекста. Вложения тут
    ///     ни при чём - они просто заняли место.
    /// </summary>
    private static bool IsRequestTooLarge(ClientResultException exception)
    {
        var message = exception.Message;
        return exception.Status == 413
               || message.Contains("length limit exceeded", StringComparison.OrdinalIgnoreCase)
               || message.Contains("too large", StringComparison.OrdinalIgnoreCase)
               || message.Contains("maximum context length", StringComparison.OrdinalIgnoreCase)
               || message.Contains("maximum model length", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Что убрать из вложений перед повтором: если среди них есть видео рядом с картинками -
    ///     сначала видео (их декодирование капризнее всего), иначе - всё.
    /// </summary>
    private static List<EmbeddedMedia> SelectMediaToDrop(List<EmbeddedMedia> embedded)
    {
        var videos = embedded.Where(static x => x.Media.Kind is not PreparedMediaKind.Image).ToList();
        return videos.Count > 0 && videos.Count < embedded.Count ? videos : embedded.ToList();
    }

    private ChatOptions CreateChatOptions(bool banCjk)
    {
        return new()
        {
            ConversationId = Guid.NewGuid().ToString("N"),
            Tools = [.. _tools.GetTools(), _modelInfoTool],
            AllowMultipleToolCalls = true,
            ToolMode = new AutoChatToolMode(),
            RawRepresentationFactory = banCjk
                ? static _ => LlmRawRequestFactory.CreateChatCompletionOptions(true)
                : static _ => LlmRawRequestFactory.CreateChatCompletionOptions(false)
        };
    }

    /// <summary>
    ///     Текст ответа, который уйдёт в чат.
    /// </summary>
    /// <remarks>
    ///     <see cref="ChatResponse.Text" /> склеивает текст всех сообщений ответа, а
    ///     <see cref="FunctionInvokingChatClient" /> складывает туда и промежуточные реплики модели
    ///     между вызовами инструментов. Наружу идёт только финальный ответ: всё, что модель написала
    ///     после последнего вызова инструмента (финальный текст может занимать несколько сообщений подряд).
    /// </remarks>
    private string ExtractAnswer(ChatResponse response)
    {
        var lastToolCallIndex = response.Messages
            .ToList()
            .FindLastIndex(static message => message.Contents.Any(static content => content is FunctionCallContent));
        var finalText = string.Concat(response.Messages
            .Skip(lastToolCallIndex + 1)
            .Where(static message => message.Role == ChatRole.Assistant)
            .Select(static message => message.Text));
        // Рассуждения, которые сервер модели не отделил от ответа, в чат уходить не должны
        var withoutReasoning = LeakedReasoning.Strip(finalText);
        if (withoutReasoning.Length != finalText.Length)
        {
            Log.LeakedReasoningRemoved(_logger, finalText.Length - withoutReasoning.Length);
        }

        // Служебную разметку истории (заголовок, строку реплая, разделитель) модель
        // воспроизводить не должна, но на всякий случай из начала ответа она вычищается
        var answer = ChatTranscriptFormat.StripLeakedMarkup(withoutReasoning).Trim();
        return string.IsNullOrWhiteSpace(answer) ? _options.DefaultResponse : answer;
    }

    /// <summary>
    ///     Собирает всё, из чего состоит запрос к модели: системный промпт, историю чата с
    ///     ранними сообщениями ветки и цитатами, текущее сообщение и вложения, которые уедут
    ///     в запрос нативно.
    /// </summary>
    private async Task<LlmRequest> BuildRequestAsync(ChatWithLlmCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var message = command.Message;
        var chatId = message.Chat.Id;
        var contextMessages = await _storage.SelectContextMessagesAsync(message, cancellationToken);
        var customPrompt = await ResolveCustomPromptAsync(command, cancellationToken);
        var own = await CollectAttachmentsAsync(chatId, message, true, cancellationToken);
        // На эфемерное сообщение (id 0) по id не сослаться - его вложения не ищем
        var reply = message.ReplyToMessage is null or { MessageId: 0 }
            ? MessageAttachments.Empty
            : await CollectAttachmentsAsync(chatId, message.ReplyToMessage, false, cancellationToken);

        // Само сообщение и остальные части его альбома в историю не попадают: их текст и
        // вложения уезжают в запрос отдельно, иначе картинки оказались бы в контексте дважды
        var currentMessageIds = own.Parts
            .Select(static x => x.MessageId)
            .Append(message.MessageId)
            .ToHashSet();
        var thread = await LoadThreadMessagesAsync(message, contextMessages, currentMessageIds, cancellationToken);
        var quoted = await LoadQuotedMessagesAsync(chatId, contextMessages, thread, currentMessageIds, cancellationToken);

        // Подписи участников - одни и те же во всём запросе; автор текущего сообщения
        // регистрируется последним, чтобы его подпись была самой свежей
        var authors = ChatAuthorDirectory.FromMessages(contextMessages.Concat(thread).Concat(quoted).Concat(reply.Parts));
        var currentAuthor = DescribeAuthor(message.From, message.SenderChat);
        if (message.From is not null)
        {
            authors.Register(message.From.Id, currentAuthor);
        }

        var request = new LlmRequest(
            LlmChatSystemPrompt.Build(_options.BotName, command.Self.Username, _capabilities, customPrompt, currentAuthor),
            contextMessages,
            thread,
            quoted,
            currentMessageIds,
            authors,
            currentAuthor,
            own,
            reply,
            customPrompt);

        // Вложения своего сообщения и реплая модель видит сама - они уезжают в запрос медиа-частями.
        // Сколько места на них есть, понятно по тексту запроса: тело целиком обязано влезть в лимит
        // сервера модели
        var textBytes = MeasureTextBytes(RenderMessages(command, request, [], []));
        request.Embedded = await PrepareEmbeddedMediaAsync(own, reply, new(textBytes), cancellationToken);

        // CJK в ответе запрещается, только когда ни сообщение, ни реплай, ни дополнительная просьба
        // его не касаются: перевести на китайский или разобрать иероглифы бот по-прежнему может
        if (_options.CjkGuard)
        {
            request.BanCjk = !CjkText.MayBeNeeded(CjkProbeTexts(message, own, reply, customPrompt));
            if (!request.BanCjk)
            {
                Log.CjkAllowed(_logger, chatId);
            }
        }

        return request;
    }

    /// <summary>
    ///     Тексты, по которым видно, может ли ответу понадобиться CJK: само сообщение с частями
    ///     альбома, сообщение, на которое ответили, выделенная в нём цитата, описания их вложений
    ///     и дополнительная просьба. История чата не в счёт: CJK в старых сообщениях не значит,
    ///     что он нужен в этом ответе.
    /// </summary>
    private static IEnumerable<string?> CjkProbeTexts(
        Message message,
        MessageAttachments own,
        MessageAttachments reply,
        AppliedCustomPrompt customPrompt)
    {
        yield return message.Text;
        yield return message.Caption;
        yield return message.Quote?.Text;
        yield return message.ReplyToMessage?.Text;
        yield return message.ReplyToMessage?.Caption;
        yield return own.Caption;
        yield return reply.Caption;
        yield return customPrompt.Prompt;
        foreach (var part in own.Parts.Concat(reply.Parts))
        {
            yield return part.Text;
            yield return part.Caption;
        }

        foreach (var attachment in own.Attachments.Concat(reply.Attachments))
        {
            yield return attachment.Media.ShortDescription;
        }
    }

    /// <summary>
    ///     Реплики запроса для заданного набора нативно приложенных вложений.
    /// </summary>
    /// <param name="command">Команда с текущим сообщением.</param>
    /// <param name="request">Собранный запрос.</param>
    /// <param name="embedded">Вложения, которые уедут медиа-частями.</param>
    /// <param name="rejected">Вложения, которые сервер модели принять отказался: они описываются текстом.</param>
    private ChatMessage[] RenderMessages(
        ChatWithLlmCommand command,
        LlmRequest request,
        IReadOnlyList<EmbeddedMedia> embedded,
        IReadOnlyList<EmbeddedMedia> rejected)
    {
        var currentMessageBlock = BuildCurrentMessageBlock(command, request, embedded, rejected);
        // Медиа-части идут перед текстом: маркеры подменит на image_url/video_url MultimodalChatClient,
        // и модель увидит вложения раньше, чем текст о них
        var currentMessageMedia = embedded
            .Select(static x => (AIContent) new AttachedMediaContent(x.Media))
            .ToArray();
        // Сообщение, на которое отвечают, часто ещё в окне истории: там его вложения тоже
        // ссылаются на свои медиа-части, а не на состояние описания
        var embeddedReferences = embedded
            .Select(static (x, i) => new EmbeddedMediaReference(x.Attachment.MessageId, x.Attachment.Media.Order, i + 1, IsStaticPreview(x)))
            .ToArray();
        var conversation = ChatTranscriptBuilder.BuildConversation(new(
            request.ContextMessages,
            request.ThreadMessages,
            request.QuotedMessages,
            request.CurrentMessageIds,
            request.Authors,
            currentMessageBlock,
            currentMessageMedia,
            embeddedReferences,
            _timeProvider.GetUtcNow()));
        var messages = new List<ChatMessage>(conversation.Length + 1)
        {
            new(ChatRole.System, request.SystemPrompt)
        };
        messages.AddRange(conversation);
        return messages.ToArray();
    }

    /// <summary>
    ///     Сколько байт займёт текст запроса в UTF-8 - с запасом на экранирование в JSON.
    /// </summary>
    private static long MeasureTextBytes(ChatMessage[] messages)
    {
        var bytes = messages.Sum(static message => message.Contents
            .OfType<TextContent>()
            .Sum(static content => (long) Encoding.UTF8.GetByteCount(content.Text)));
        return bytes + (bytes / 10);
    }

    /// <summary>
    ///     Ранние сообщения ветки реплаев, к которой относится текущее сообщение, - те, что в окно
    ///     истории уже не попали: корень ветки и самые свежие из остальных, в пределах бюджета.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         В Telegram у всех сообщений цепочки реплаев общий <see cref="Message.MessageThreadId" /> -
    ///         id её первого сообщения. Длинная цепочка быстро выходит за окно истории, и без её начала
    ///         модель теряет нить разговора.
    ///     </para>
    ///     <para>
    ///         Ищутся сообщения ветки, отправленные раньше начала окна истории: окно - это все
    ///         сообщения чата подряд, начиная с самого раннего в нём, и всё, что новее, модель и так
    ///         видит. В оживлённой ветке её свежие сообщения целиком лежат в окне, и выборка по ним
    ///         не дала бы ничего, кроме корня.
    ///     </para>
    /// </remarks>
    private async Task<DbChatMessage[]> LoadThreadMessagesAsync(
        Message message,
        DbChatMessage[] contextMessages,
        HashSet<int> currentMessageIds,
        CancellationToken cancellationToken)
    {
        if (message.MessageThreadId is not { } threadId || threadId <= 0)
        {
            return [];
        }

        var chatId = message.Chat.Id;
        var known = contextMessages
            .Where(static x => !x.IsEphemeral)
            .Select(static x => x.MessageId)
            .Concat(currentMessageIds)
            .ToHashSet();
        // Эфемерные сообщения (id 0) окно не определяют; пустое окно - история начинается с текущего сообщения
        var windowStart = contextMessages
            .Where(static x => !x.IsEphemeral)
            .Select(static x => x.MessageId)
            .DefaultIfEmpty(message.MessageId)
            .Min();
        var rows = await _storage.SelectThreadMessagesAsync(chatId, threadId, windowStart, ThreadMessagesLimit, cancellationToken);
        var candidates = rows
            .Where(x => !known.Contains(x.MessageId))
            .ToList();
        if (!known.Contains(threadId) && candidates.All(x => x.MessageId != threadId))
        {
            // Длинная ветка: её корень - то, с чего начался разговор, - старше выборки
            var root = await _storage.SelectMessagesAsync(chatId, [threadId], cancellationToken);
            candidates.InsertRange(0, root);
        }

        var selected = FitThreadBudget(candidates, threadId);
        if (selected.Length > 0)
        {
            Log.ThreadMessagesAdded(_logger, selected.Length, threadId);
        }

        return selected;
    }

    /// <summary>
    ///     Корень ветки и самые свежие её сообщения, сколько влезет в бюджет, - в хронологическом порядке.
    /// </summary>
    private static DbChatMessage[] FitThreadBudget(List<DbChatMessage> candidates, int threadId)
    {
        var budget = ThreadContextBudgetChars;
        var selected = new List<DbChatMessage>(candidates.Count);
        var root = candidates.FirstOrDefault(x => x.MessageId == threadId);
        if (root is not null)
        {
            budget -= MeasureChars(root);
            selected.Add(root);
        }

        foreach (var candidate in candidates
                     .Where(x => x.MessageId != threadId)
                     .OrderByDescending(static x => x.Date)
                     .ThenByDescending(static x => x.MessageId))
        {
            var size = MeasureChars(candidate);
            if (size > budget)
            {
                break;
            }

            budget -= size;
            selected.Add(candidate);
        }

        return selected
            .OrderBy(static x => x.Date)
            .ThenBy(static x => x.MessageId)
            .ToArray();
    }

    private static int MeasureChars(DbChatMessage message)
    {
        return (message.Text?.Length ?? 0)
               + (message.Caption?.Length ?? 0)
               + message.Media.Sum(static x => x.ShortDescription?.Length ?? 0);
    }

    /// <summary>
    ///     Догружает сообщения, на которые ссылаются реплаи из истории, но которые в окно истории
    ///     не попали: без них строка реплая не смогла бы процитировать, на что отвечали.
    /// </summary>
    /// <remarks>
    ///     Ради цитаты в 160 символов не стоит тащить из базы сотни сообщений с вложениями: берутся
    ///     только цели самых свежих реплаев.
    /// </remarks>
    private async Task<DbChatMessage[]> LoadQuotedMessagesAsync(
        long chatId,
        DbChatMessage[] contextMessages,
        DbChatMessage[] threadMessages,
        HashSet<int> currentMessageIds,
        CancellationToken cancellationToken)
    {
        var history = contextMessages.Concat(threadMessages).ToArray();
        var known = history
            .Where(static x => !x.IsEphemeral)
            .Select(static x => x.MessageId)
            .ToHashSet();
        var missing = history
            .Where(x => !currentMessageIds.Contains(x.MessageId))
            .OrderByDescending(static x => x.Date)
            .ThenByDescending(static x => x.MessageId)
            .Select(static x => x.ReplyToMessageId ?? 0)
            .Where(id => id != 0 && !known.Contains(id) && !currentMessageIds.Contains(id))
            .Distinct()
            .Take(QuotedMessagesLimit)
            .ToArray();
        if (missing.Length is 0)
        {
            return [];
        }

        return await _storage.SelectMessagesAsync(chatId, missing, cancellationToken);
    }

    /// <summary>
    ///     Готовит вложения своего сообщения и реплая к нативному показу модели: скачивает,
    ///     опознаёт формат и проверяет по капабилитям, что модель такое видит.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Что вложить не вышло - не поддерживается моделью, не скачалось или не влезло в бюджет -
    ///         уезжает текстовым описанием, как вложения из истории. Вложения реплая встраиваются
    ///         наравне со своими: спросить "что тут на картинке" чаще всего приходят реплаем.
    ///     </para>
    ///     <para>
    ///         Размер файла Telegram сообщает заранее, и то, что в бюджет заведомо не влезет, не
    ///         качается вовсе: вместо файла модель увидит его статическое превью, если оно есть.
    ///     </para>
    /// </remarks>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task<List<EmbeddedMedia>> PrepareEmbeddedMediaAsync(
        MessageAttachments own,
        MessageAttachments reply,
        EmbeddedMediaBudget budget,
        CancellationToken cancellationToken)
    {
        var embedded = new List<EmbeddedMedia>();
        if (!_capabilities.Image && !_capabilities.Video)
        {
            return embedded;
        }

        foreach (var attachment in own.Attachments.Concat(reply.Attachments))
        {
            var media = attachment.Media;
            if (!media.HasShowableFile || !_capabilities.Supports(media.Kind, media.IsAnimated))
            {
                continue;
            }

            var source = media;
            if (!budget.MayFit(media.FileSize))
            {
                if (string.IsNullOrEmpty(media.ThumbnailFileId))
                {
                    Log.MediaSkippedBySize(_logger, media.Kind, media.FileSize ?? 0, budget.Remaining);
                    continue;
                }

                // Основной файл в тело запроса не влезет - качать его незачем, хватит превью
                Log.MediaReplacedWithThumbnail(_logger, media.Kind, media.FileSize ?? 0, budget.Remaining);
                source = ThumbnailOnly(media);
            }

            try
            {
                var prepared = await _preparer.PrepareAsync(source, cancellationToken);
                if (prepared.IsFailed)
                {
                    continue;
                }

                if (!budget.TryConsume(prepared.Value.DataUrl.Length))
                {
                    Log.MediaSkippedBySize(_logger, media.Kind, prepared.Value.PayloadBytes, budget.Remaining);
                    continue;
                }

                embedded.Add(new(attachment, prepared.Value));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Одно вложение не готовится к показу - не повод отказываться от остальных
                Log.MediaPreparationFailed(_logger, ex, media.Kind);
            }
        }

        if (embedded.Count > 0)
        {
            Log.EmbeddedMediaPrepared(_logger, embedded.Count, budget.Used, budget.Limit);
        }

        return embedded;
    }

    /// <summary>
    ///     Вложение без основного файла - подготовщику останется только статическое превью.
    /// </summary>
    /// <remarks>
    ///     Именно для этого превью и хранится: "файл слишком большой, чтобы показывать его модели
    ///     целиком" (см. <see cref="DbChatMessageMedia.ThumbnailFileId" />). Копия живёт только
    ///     в рамках запроса и в базу не попадает.
    /// </remarks>
    private static DbChatMessageMedia ThumbnailOnly(DbChatMessageMedia media)
    {
        return new()
        {
            Id = media.Id,
            ChatMessageId = media.ChatMessageId,
            Order = media.Order,
            Kind = media.Kind,
            FileUniqueId = media.FileUniqueId,
            DownloadFileId = null,
            ThumbnailFileId = media.ThumbnailFileId,
            Emoji = media.Emoji,
            SetName = media.SetName,
            IsAnimated = media.IsAnimated,
            FileName = media.FileName,
            MimeType = media.MimeType,
            Duration = media.Duration,
            Attempts = media.Attempts,
            Status = media.Status,
            ShortDescription = media.ShortDescription
        };
    }

    /// <summary>
    ///     Текущее сообщение в том же формате, что и сообщения истории: заголовок, строка реплая
    ///     (с вложениями того сообщения, на которое отвечают), строки своих вложений, текст.
    /// </summary>
    /// <remarks>
    ///     Вложение, которое приложено к запросу нативно, помечено номером медиа-части; остальное
    ///     описано текстом, как вложения из истории. Если капабилити модели вложение не покрывают
    ///     и описания у него нет, в строке прямо сказано, что распознавание не поддерживается:
    ///     иначе модель решает, что разглядела его по статическому кадру.
    /// </remarks>
    private string BuildCurrentMessageBlock(
        ChatWithLlmCommand command,
        LlmRequest request,
        IReadOnlyList<EmbeddedMedia> embedded,
        IReadOnlyList<EmbeddedMedia> rejected)
    {
        var message = command.Message;
        var own = request.Own;
        var reply = request.Reply;

        // Альбом - это N сообщений с общим MediaGroupId, и в заголовке перечисляются все его части
        int[] messageIds = own.Parts.Count > 0
            ? own.Parts.Select(static x => x.MessageId).Order().ToArray()
            : [message.MessageId];
        var builder = new StringBuilder();
        builder.Append(ChatTranscriptFormat.FormatHeader(messageIds, message.Date, request.CurrentAuthor, own.Attachments.Count));

        // Если автор выделил для ответа фрагмент, Telegram присылает его рядом с реплаем:
        // вопрос задают именно о нём, поэтому цитата идёт в строку реплая целиком
        var quote = ChatTranscriptFormat.Quote(message.Quote?.Text);
        if (message.ReplyToMessage is { } replied)
        {
            if (replied.MessageId == 0)
            {
                // Реплай на эфемерное сообщение: у всех таких сообщений id 0, сослаться на него нечем
                return AppendOwnPart(builder, command, own, embedded, rejected);
            }

            builder.AppendLine().Append(BuildReplyLine(command, replied, reply, request.Authors, quote));
            if (reply.Attachments.Count > 0)
            {
                builder
                    .AppendLine()
                    .Append("  вложения сообщения #")
                    .Append(replied.MessageId.ToString(CultureInfo.InvariantCulture))
                    .Append(':');
                foreach (var attachment in reply.Attachments)
                {
                    builder.AppendLine().Append("  ").Append(DescribeAttachment(attachment, reply.Attachments.Count, embedded, rejected));
                }
            }
        }
        else if (quote.Length > 0)
        {
            // Реплай на сообщение из другого чата приходит без самого сообщения, только с цитатой
            builder.AppendLine().Append(ChatTranscriptFormat.FormatExternalReplyLine(quote));
        }

        return AppendOwnPart(builder, command, own, embedded, rejected);
    }

    /// <summary>
    ///     Конец блока текущего сообщения: строки его собственных вложений и текст вопроса.
    /// </summary>
    private string AppendOwnPart(
        StringBuilder builder,
        ChatWithLlmCommand command,
        MessageAttachments own,
        IReadOnlyList<EmbeddedMedia> embedded,
        IReadOnlyList<EmbeddedMedia> rejected)
    {
        foreach (var attachment in own.Attachments)
        {
            builder.AppendLine().Append(DescribeAttachment(attachment, own.Attachments.Count, embedded, rejected));
        }

        // У альбома подпись лежит на одной из частей, а запрос стартует по первой пришедшей -
        // поэтому текст вопроса берём из той части, где он реально оказался
        var prompt = command.Prompt?.Trim();
        if (string.IsNullOrEmpty(prompt))
        {
            prompt = own.Caption;
        }

        if (!string.IsNullOrEmpty(prompt))
        {
            builder.AppendLine().Append(prompt);
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Строка реплая текущего сообщения. Текст, цитата и автор берутся из того, что прислал
    ///     Telegram, вложения и пометка о разовой просьбе - из сохранённой истории.
    /// </summary>
    /// <param name="command">Команда с текущим сообщением.</param>
    /// <param name="replied">Сообщение, на которое отвечают.</param>
    /// <param name="reply">Его вложения и пометка из сохранённой истории.</param>
    /// <param name="authors">Подписи участников.</param>
    /// <param name="quote">
    ///     Фрагмент, который автор выделил для ответа, или пустая строка, если отвечают на всё
    ///     сообщение. Если он есть, в кавычках стоит он, а не начало сообщения.
    /// </param>
    private static string BuildReplyLine(
        ChatWithLlmCommand command,
        Message replied,
        MessageAttachments reply,
        ChatAuthorDirectory authors,
        string quote)
    {
        var isBotMessage = replied.From?.Id == command.Self.Id || reply.Parts.Any(static x => x.IsLlmReplyToMessage);
        var isQuote = quote.Length > 0;
        var excerpt = isQuote ? quote : ExcerptRepliedMessage(replied, reply);
        if (isBotMessage)
        {
            // Цитата уезжает в промпт дословно, в обход истории: без пометки чужая разовая
            // стилистика перетекла бы в текущий ответ мимо всех правил
            var note = reply.CustomPromptScope is DbCustomPromptScope.None
                ? null
                : ChatTranscriptFormat.FormatReplyCustomPromptNote(reply.CustomPromptScope, authors.Resolve(reply.CustomPromptUserId));
            return ChatTranscriptFormat.FormatBotReplyLine(replied.MessageId, excerpt, note, isQuote);
        }

        var author = replied.From is { } from && authors.TryGet(from.Id, out var label)
            ? label
            : DescribeAuthor(replied.From, replied.SenderChat);
        return ChatTranscriptFormat.FormatReplyLine(replied.MessageId, author, excerpt, isQuote);
    }

    /// <summary>
    ///     Начало сообщения, на которое отвечают: метки вложений и текст.
    /// </summary>
    private static string ExcerptRepliedMessage(Message replied, MessageAttachments reply)
    {
        var text = reply.Caption ?? (replied.Text ?? replied.Caption)?.Trim();
        var markers = reply.Attachments.Select(static x => ChatTranscriptFormat.FormatMediaMarker(x.Media));
        return ChatTranscriptFormat.Excerpt(string.Join(' ', markers.Append(text).Where(static x => !string.IsNullOrEmpty(x))));
    }

    /// <summary>
    ///     Подпись автора по данным Telegram. Сообщения от имени канала или группы приходят
    ///     без пользователя - тогда подписью служит название чата-отправителя.
    /// </summary>
    private static string DescribeAuthor(User? from, Chat? senderChat)
    {
        return from is not null
            ? ChatTranscriptFormat.FormatAuthor(from.Id, from.FirstName, from.LastName, from.Username)
            : ChatTranscriptFormat.FormatAuthor(null, senderChat?.Title, null, senderChat?.Username);
    }

    /// <summary>
    ///     Строка вложения текущего сообщения или реплая: номер медиа-части, если вложение
    ///     приложено к запросу нативно, иначе текстовое описание.
    /// </summary>
    private string DescribeAttachment(
        PromptAttachment attachment,
        int count,
        IReadOnlyList<EmbeddedMedia> embedded,
        IReadOnlyList<EmbeddedMedia> rejected)
    {
        var media = attachment.Media;
        for (var i = 0; i < embedded.Count; i++)
        {
            if (ReferenceEquals(embedded[i].Attachment, attachment))
            {
                return ChatTranscriptFormat.FormatEmbeddedMediaLine(
                    media,
                    attachment.Order,
                    count,
                    i + 1,
                    IsStaticPreview(embedded[i]),
                    RenderingNote(embedded[i]));
            }
        }

        var description = rejected.Any(x => ReferenceEquals(x.Attachment, attachment))
            ? ChatTranscriptFormat.DescribeRejectedMedia(media)
            : ChatTranscriptFormat.DescribeAttachment(media, _capabilities.Supports(media.Kind, media.IsAnimated));
        return ChatTranscriptFormat.FormatMediaLine(media, attachment.Order, count, description);
    }

    /// <summary>
    ///     Вместо движущегося вложения модель видит только его статическое превью - пусть знает.
    /// </summary>
    private static bool IsStaticPreview(EmbeddedMedia embedded)
    {
        return embedded.Media.IsThumbnailFallback && embedded.Attachment.Media.IsAnimated;
    }

    /// <summary>
    ///     Оговорка для анимированного стикера, кадры которого отрисованы у себя: прозрачный фон
    ///     заменён серым, и без пометки модель описывает его как часть рисунка.
    /// </summary>
    private static string? RenderingNote(EmbeddedMedia embedded)
    {
        return embedded.Media.Animation is null ? null : PreparedMedia.RenderedAnimationBackgroundNote;
    }

    /// <summary>
    ///     Собирает вложения логического сообщения: если это часть альбома, то вложения всех его частей
    ///     в порядке отправки, иначе - вложения одного сообщения.
    /// </summary>
    /// <remarks>
    ///     Пачку картинок Telegram разбирает на отдельные сообщения, и запрос стартует по первой
    ///     пришедшей части: свой альбом сначала ждём, иначе ответ уйдёт по половине пачки. Альбом
    ///     реплая не ждём - к моменту реплая он давно приехал целиком.
    /// </remarks>
    private async Task<MessageAttachments> CollectAttachmentsAsync(
        long chatId,
        Message message,
        bool waitForAlbum,
        CancellationToken cancellationToken)
    {
        var mediaGroupId = message.MediaGroupId;
        var isAlbum = !string.IsNullOrEmpty(mediaGroupId);

        DbChatMessage[] rows;
        if (isAlbum)
        {
            if (waitForAlbum)
            {
                await _mediaGroupTracker.WaitForSettleAsync(chatId, mediaGroupId!, cancellationToken);
            }

            rows = await _storage.SelectMediaGroupMessagesAsync(chatId, mediaGroupId!, cancellationToken);
        }
        else
        {
            rows = await SelectSingleMessageAsync(chatId, message.MessageId, cancellationToken);
        }

        var attachments = new List<PromptAttachment>();
        string? caption = null;
        var customPromptScope = DbCustomPromptScope.None;
        long? customPromptUserId = null;
        foreach (var row in rows)
        {
            // Подпись у альбома одна на всю пачку и лежит на произвольной его части
            if (string.IsNullOrEmpty(caption))
            {
                caption = (row.Caption ?? row.Text)?.Trim();
            }

            // Пометка бывает только у ответов бота, а они альбомами не приходят - берём первую
            if (customPromptScope is DbCustomPromptScope.None)
            {
                customPromptScope = row.CustomPromptScope;
                customPromptUserId = row.CustomPromptUserId;
            }

            foreach (var media in row.Media.OrderBy(static x => x.Order))
            {
                attachments.Add(new(attachments.Count + 1, row.MessageId, media));
            }
        }

        return new(rows, attachments, caption, customPromptScope, customPromptUserId);
    }

    private async Task<DbChatMessage[]> SelectSingleMessageAsync(long chatId, int messageId, CancellationToken cancellationToken)
    {
        var row = await _storage.SelectMessageAsync(chatId, messageId, cancellationToken);
        return row is null ? [] : [row];
    }

    /// <summary>
    ///     Находит дополнительную просьбу для текущего ответа: персональная просьба автора запроса
    ///     перебивает заданную на весь чат.
    /// </summary>
    private async Task<AppliedCustomPrompt> ResolveCustomPromptAsync(ChatWithLlmCommand command, CancellationToken cancellationToken)
    {
        var chatId = command.Message.Chat.Id;
        if (command.Message.From is not null)
        {
            var personalPrompt = await _systemPrompt.GetUserChatPromptAsync(chatId, command.Message.From.Id, cancellationToken);
            if (!personalPrompt.IsFailed)
            {
                return AppliedCustomPrompt.ForUser(command.Message.From.Id, personalPrompt.Value);
            }
        }

        var chatPrompt = await _systemPrompt.GetChatPromptAsync(chatId, cancellationToken);
        if (!chatPrompt.IsFailed)
        {
            return AppliedCustomPrompt.ForChat(chatPrompt.Value);
        }

        return AppliedCustomPrompt.None;
    }

    /// <summary>
    ///     Всё, из чего собирается запрос к основной модели. Вложения готовятся один раз, а реплики
    ///     можно пересобрать с другим набором вложений - если сервер модели какие-то из них не принял.
    /// </summary>
    private sealed class LlmRequest
    {
        public LlmRequest(
            string systemPrompt,
            DbChatMessage[] contextMessages,
            DbChatMessage[] threadMessages,
            DbChatMessage[] quotedMessages,
            HashSet<int> currentMessageIds,
            ChatAuthorDirectory authors,
            string currentAuthor,
            MessageAttachments own,
            MessageAttachments reply,
            AppliedCustomPrompt customPrompt)
        {
            SystemPrompt = systemPrompt;
            ContextMessages = contextMessages;
            ThreadMessages = threadMessages;
            QuotedMessages = quotedMessages;
            CurrentMessageIds = currentMessageIds;
            Authors = authors;
            CurrentAuthor = currentAuthor;
            Own = own;
            Reply = reply;
            CustomPrompt = customPrompt;
        }

        public string SystemPrompt { get; }

        public DbChatMessage[] ContextMessages { get; }

        public DbChatMessage[] ThreadMessages { get; }

        public DbChatMessage[] QuotedMessages { get; }

        public HashSet<int> CurrentMessageIds { get; }

        public ChatAuthorDirectory Authors { get; }

        public string CurrentAuthor { get; }

        public MessageAttachments Own { get; }

        public MessageAttachments Reply { get; }

        /// <summary>
        ///     Дополнительная просьба, под которой сформирован ответ. Уезжает вместе с ответом
        ///     в историю чата: по ней следующие запросы отличают чужую разовую стилистику
        ///     от обычного стиля бота.
        /// </summary>
        public AppliedCustomPrompt CustomPrompt { get; }

        /// <summary>
        ///     Вложения, подготовленные к показу модели медиа-частями.
        /// </summary>
        public List<EmbeddedMedia> Embedded { get; set; } = [];

        /// <summary>
        ///     Попросить сервер модели не пускать CJK-токены в ответ.
        /// </summary>
        public bool BanCjk { get; set; }
    }

    /// <summary>
    ///     Вложения логического сообщения (одного или собранного из частей альбома) вместе с подписью,
    ///     которая к ним прилагалась, и сохранёнными строками истории, из которых всё это собрано.
    /// </summary>
    private sealed class MessageAttachments
    {
        public static readonly MessageAttachments Empty = new([], [], null, DbCustomPromptScope.None, null);

        public MessageAttachments(
            IReadOnlyList<DbChatMessage> parts,
            IReadOnlyList<PromptAttachment> attachments,
            string? caption,
            DbCustomPromptScope customPromptScope,
            long? customPromptUserId)
        {
            Parts = parts;
            Attachments = attachments;
            Caption = caption;
            CustomPromptScope = customPromptScope;
            CustomPromptUserId = customPromptUserId;
        }

        /// <summary>
        ///     Сохранённые строки истории: одна у обычного сообщения, по одной на часть у альбома.
        ///     Пусто, если сообщение в историю не попало (например, пришло до появления бота в чате).
        /// </summary>
        public IReadOnlyList<DbChatMessage> Parts { get; }

        public IReadOnlyList<PromptAttachment> Attachments { get; }

        public string? Caption { get; }

        /// <summary>
        ///     Пометка исходного сообщения. Значима для сообщения, на которое сделан реплай:
        ///     его текст уезжает в промпт напрямую, в обход истории, и без пометки чужая разовая
        ///     стилистика протекла бы мимо всех предупреждений.
        /// </summary>
        public DbCustomPromptScope CustomPromptScope { get; }

        public long? CustomPromptUserId { get; }
    }

    /// <summary>
    ///     Вложение, готовое к попаданию в промпт: с номером в общей очереди вложений логического
    ///     сообщения и с Id того сообщения, в котором оно физически пришло.
    /// </summary>
    private sealed class PromptAttachment
    {
        public PromptAttachment(int order, int messageId, DbChatMessageMedia media)
        {
            Order = order;
            MessageId = messageId;
            Media = media;
        }

        public int Order { get; }
        public int MessageId { get; }
        public DbChatMessageMedia Media { get; }
    }

    /// <summary>
    ///     Вложение, которое уедет в запрос к модели само по себе - медиа-частью,
    ///     а не текстовым описанием.
    /// </summary>
    private sealed class EmbeddedMedia(PromptAttachment attachment, PreparedMedia media)
    {
        public PromptAttachment Attachment { get; } = attachment;

        public PreparedMedia Media { get; } = media;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Processing LLM request from {Username} ({UserId})")]
        public static partial void ProcessingLlmRequest(ILogger logger, string? username, long? userId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Attaching {MediaCount} media item(s) to the LLM request natively: {PayloadChars} of {BudgetChars} chars of the media budget")]
        public static partial void EmbeddedMediaPrepared(ILogger logger, int mediaCount, long payloadChars, long budgetChars);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} of {FileSize} bytes does not fit into the remaining {RemainingChars} chars of the LLM request, describing it with text")]
        public static partial void MediaSkippedBySize(ILogger logger, DbMediaKind kind, long fileSize, long remainingChars);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} of {FileSize} bytes does not fit into the remaining {RemainingChars} chars of the LLM request, showing its thumbnail instead")]
        public static partial void MediaReplacedWithThumbnail(ILogger logger, DbMediaKind kind, long fileSize, long remainingChars);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to prepare {Kind} for embedding into the LLM request")]
        public static partial void MediaPreparationFailed(ILogger logger, Exception exception, DbMediaKind kind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "LLM rejected the request with attached media (HTTP {Status}), retrying without {DroppedCount} of them ({KeptCount} left)")]
        public static partial void EmbeddedMediaRejected(ILogger logger, Exception exception, int status, int droppedCount, int keptCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "LLM request with attached media did not fit into the server limits (HTTP {Status}), retrying without {DroppedCount} of them ({KeptCount} left)")]
        public static partial void EmbeddedMediaDroppedBySize(ILogger logger, Exception exception, int status, int droppedCount, int keptCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "LLM answer in chat {ChatId} was cut off by the output token limit")]
        public static partial void ResponseTruncatedByLength(ILogger logger, long chatId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Removed {Length} characters of reasoning the model server left in the LLM answer")]
        public static partial void LeakedReasoningRemoved(ILogger logger, int length);

        [LoggerMessage(Level = LogLevel.Information, Message = "CJK is allowed in the LLM answer in chat {ChatId}: the request involves Chinese, Japanese or Korean")]
        public static partial void CjkAllowed(ILogger logger, long chatId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Added {Count} earlier message(s) of reply thread {ThreadId} to the LLM context")]
        public static partial void ThreadMessagesAdded(ILogger logger, int count, int threadId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to invoke LLM or process media")]
        public static partial void LlmInvocationOrImageProcessingFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "LLM request in chat {ChatId} did not complete in time")]
        public static partial void RequestTimedOut(ILogger logger, Exception exception, long chatId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HTTP request to the LLM in chat {ChatId} timed out")]
        public static partial void LlmHttpRequestTimedOut(ILogger logger, Exception exception, long chatId);

        [LoggerMessage(Level = LogLevel.Information, Message = "LLM request in chat {ChatId} was aborted by application shutdown")]
        public static partial void RequestAbortedByShutdown(ILogger logger, long chatId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Returned the LLM request of user {UserId} in chat {ChatId} to the daily limit: no answer was delivered")]
        public static partial void QuotaRefunded(ILogger logger, long chatId, long userId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to return the LLM request of user {UserId} in chat {ChatId} to the daily limit")]
        public static partial void QuotaRefundFailed(ILogger logger, Exception exception, long chatId, long userId);
    }
}

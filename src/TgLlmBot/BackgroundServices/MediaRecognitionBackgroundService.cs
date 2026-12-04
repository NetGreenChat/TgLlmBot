using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.MediaDescriptions;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Descriptions;
using TgLlmBot.Services.Media;
using TgLlmBot.Utils;

namespace TgLlmBot.BackgroundServices;

/// <summary>
///     Разбирает per-chat очереди описаний: скачивает вложения и просит основную модель описать
///     их компактно - с оглядкой на историю чата. Готовые описания оседают в базе.
/// </summary>
/// <remarks>
///     <para>
///         Ответ бота от этого воркера не зависит: вложения сообщений, на которые бот отвечает,
///         уезжают в ответный запрос сами по себе. Здесь готовится память на будущее - описания
///         нужны затем, чтобы через час спросить про присланную картинку было о чём.
///     </para>
///     <para>
///         Каждая попытка описать вложение записывается в базу до начала работы с файлом
///         (<see cref="ITelegramMessageStorage.RegisterMediaAttemptAsync" />). Временный сбой
///         (сервер модели перезапускается, сеть, Telegram) оставляет вложение недоделанным -
///         его повторит следующий проход подчистки, - пока попытки не кончатся. Вложение,
///         исчерпавшее попытки, сразу становится <see cref="DbMediaRecognitionStatus.Failed" />,
///         без работы с файлом: так даже стикер, который роняет процесс целиком, после рестартов
///         не будет ронять его по кругу.
///     </para>
/// </remarks>
public partial class MediaRecognitionBackgroundService : BackgroundService
{
    private readonly LlmCapabilitiesConfiguration _capabilities;
    private readonly IMediaDescriptionCache _descriptionCache;
    private readonly IMediaDescriber _describer;
    private readonly ILogger<MediaRecognitionBackgroundService> _logger;
    private readonly MediaRecognitionBackgroundServiceOptions _options;
    private readonly IMediaPreparer _preparer;
    private readonly IMediaRecognitionQueues _queues;
    private readonly ITelegramMessageStorage _storage;

    /// <summary>
    ///     Сообщения, задания по которым подчистка уже переставила в очередь или которые сейчас
    ///     обрабатываются, - подчистка их пропускает.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _inFlightMessages = new();

    private readonly TimeProvider _timeProvider;

    public MediaRecognitionBackgroundService(
        MediaRecognitionBackgroundServiceOptions options,
        TimeProvider timeProvider,
        IMediaRecognitionQueues queues,
        IMediaPreparer preparer,
        IMediaDescriber describer,
        IMediaDescriptionCache descriptionCache,
        ITelegramMessageStorage storage,
        LlmCapabilitiesConfiguration capabilities,
        ILogger<MediaRecognitionBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(queues);
        ArgumentNullException.ThrowIfNull(preparer);
        ArgumentNullException.ThrowIfNull(describer);
        ArgumentNullException.ThrowIfNull(descriptionCache);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _timeProvider = timeProvider;
        _queues = queues;
        _preparer = preparer;
        _describer = describer;
        _descriptionCache = descriptionCache;
        _storage = storage;
        _capabilities = capabilities;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        var readers = _queues.Readers;
        Log.BackgroundServiceStarted(_logger, readers.Count);
        try
        {
            // Каждый чат обрабатывается своим воркером, поэтому задания из разных чатов идут параллельно,
            // а внутри одного чата - строго последовательно.
            var workers = new List<Task>(readers.Count + 1);
            foreach (var (chatId, reader) in readers)
            {
                // stoppingToken намеренно не передаётся в Task.Run - воркер сам обрабатывает отмену внутри
                workers.Add(Task.Run(() => ProcessChatQueueAsync(chatId, reader, stoppingToken), CancellationToken.None));
            }

            workers.Add(Task.Run(() => SweepUnfinishedMediaAsync(stoppingToken), CancellationToken.None));
            await Task.WhenAll(workers);
        }
        finally
        {
            Log.BackgroundServiceCompleted(_logger);
        }
    }

    /// <summary>
    ///     Периодически возвращает в очередь вложения, застрявшие на полпути.
    /// </summary>
    /// <remarks>
    ///     Подбирает и не описанное с прошлого запуска, и не поместившееся в переполненную очередь,
    ///     и отложенное после временного сбоя: в базе такие вложения висят в состоянии
    ///     <see cref="DbMediaRecognitionStatus.Pending" />. Вложение остаётся Pending всё время,
    ///     пока задание стоит в очереди и обрабатывается, поэтому уже переставленное подчистка
    ///     пропускает: иначе на разгребании длинной очереди каждый проход набивал бы её копиями
    ///     того, что в ней и так лежит. Что в очередь не встало, подчистка не запоминает - его
    ///     подберёт следующий проход.
    /// </remarks>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task SweepUnfinishedMediaAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var unfinishedMessages = await _storage.SelectMessagesWithUnfinishedMediaAsync([.. _queues.Readers.Keys], stoppingToken);
                var requeued = 0;
                var deferred = 0;
                foreach (var unfinishedMessage in unfinishedMessages)
                {
                    if (unfinishedMessage.Media.Count is 0)
                    {
                        continue;
                    }

                    var key = unfinishedMessage.Id;
                    if (!_inFlightMessages.TryAdd(key, 0))
                    {
                        continue;
                    }

                    var job = new MediaRecognitionJob(unfinishedMessage);
                    if (_queues.TryEnqueue(unfinishedMessage.ChatId, job))
                    {
                        requeued++;
                    }
                    else
                    {
                        // В очередь не встало (переполнена) - пусть попробует следующий проход
                        _inFlightMessages.TryRemove(key, out _);
                        deferred++;
                    }
                }

                if (requeued > 0)
                {
                    Log.UnfinishedMediaRequeued(_logger, requeued);
                }

                if (deferred > 0)
                {
                    Log.UnfinishedMediaDeferred(_logger, deferred);
                }

                await Task.Delay(_options.SweepInterval, _timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // graceful shutdown
                return;
            }
            catch (Exception ex)
            {
                // Не смогли подобрать хвост - не повод не обрабатывать новые сообщения
                Log.SweepFailed(_logger, ex);
                try
                {
                    await Task.Delay(_options.SweepInterval, _timeProvider, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    [SuppressMessage("ReSharper", "RedundantWithCancellation")]
    private async Task ProcessChatQueueAsync(
        long chatId,
        ChannelReader<MediaRecognitionJob> reader,
        CancellationToken stoppingToken)
    {
        Log.ChatWorkerStarted(_logger, chatId);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await foreach (var job in reader.ReadAllAsync(stoppingToken).WithCancellation(stoppingToken))
                    {
                        await HandleJobAsync(job, stoppingToken);
                    }

                    // очередь завершена и вычитана до конца
                    break;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // graceful shutdown
                    break;
                }
                catch (Exception ex)
                {
                    Log.UnknownException(_logger, chatId, ex);
                }
            }
        }
        finally
        {
            Log.ChatWorkerCompleted(_logger, chatId);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task HandleJobAsync(MediaRecognitionJob job, CancellationToken cancellationToken)
    {
        Log.HandlingJob(_logger, job.ChatId, job.MessageId);
        // Задание, поставленное при приёме сообщения, подчистка не помечала: пока оно
        // обрабатывается, повторная постановка того же сообщения только сожгла бы лишнюю попытку
        _inFlightMessages.TryAdd(job.StoredMessageId, 0);
        try
        {
            // Перечитываем строку из базы: статус вложений могли изменить соседние задания
            var row = await _storage.SelectMessageByIdAsync(job.StoredMessageId, cancellationToken);
            if (row is null)
            {
                return;
            }

            var context = new JobContext(row, _storage, _options.BotName);
            foreach (var media in row.Media.OrderBy(static x => x.Order))
            {
                if (media.Status is not DbMediaRecognitionStatus.Pending)
                {
                    continue;
                }

                if (await ProcessMediaAsync(context, media, cancellationToken))
                {
                    // Результат сохраняется сразу, по одному вложению: если следующее уронит
                    // процесс, готовое уже не пропадёт
                    await _storage.UpdateMediaAsync([media], cancellationToken);
                }
            }

            Log.HandledJob(_logger, job.ChatId, job.MessageId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // graceful shutdown: недоделанное подберёт следующий проход подчистки
        }
        catch (Exception ex)
        {
            // Вложение осталось Pending, а попытка уже засчитана: подчистка повторит его,
            // пока попытки не кончатся, - бесконечного повтора не будет
            Log.JobFailed(_logger, job.ChatId, job.MessageId, ex);
        }
        finally
        {
            // Задание разобрано - подчистка снова вправе переставить сообщение, если что-то
            // осталось Pending (например, отложено после временного сбоя)
            _inFlightMessages.TryRemove(job.StoredMessageId, out _);
        }
    }

    /// <summary>
    ///     Описывает одно вложение и меняет его состояние.
    /// </summary>
    /// <returns>
    ///     <see langword="true" />, если состояние вложения изменилось и его нужно сохранить;
    ///     <see langword="false" />, если вложение остаётся Pending до следующей попытки или его уже нет.
    /// </returns>
    private async Task<bool> ProcessMediaAsync(JobContext context, DbChatMessageMedia media, CancellationToken cancellationToken)
    {
        if (!_capabilities.Supports(media.Kind, media.IsAnimated))
        {
            // Капабилити модели вложение не покрывают: ни качать, ни описывать его незачем -
            // в историю уходит пометка, что распознавание такого вложения не поддерживается
            media.ShortDescription = LlmCapabilitiesConfiguration.DescribeUnsupported(media.Kind, media.IsAnimated);
            media.Status = DbMediaRecognitionStatus.Unsupported;
            return true;
        }

        if (!media.HasShowableFile)
        {
            // Показать модели нечего: у вложения нет ни своего файла, ни превью
            media.Status = DbMediaRecognitionStatus.Unsupported;
            return true;
        }

        // Кэш описаний - только для стикеров: они прилетают в чат одни и те же по многу раз,
        // а картинки, гифки и видео дешевле описать заново, чем хранить их описания вечно.
        // Кэш у каждого чата свой: описание снято с оглядкой на историю этого чата
        var chatId = context.Message.ChatId;
        CachedMediaDescription? cached = null;
        if (media.Kind is DbMediaKind.Sticker)
        {
            var lookup = await _descriptionCache.TryGetAsync(chatId, media.FileUniqueId, cancellationToken);
            cached = lookup.IsFailed ? null : lookup.Value;
        }

        // Описание, снятое с самого стикера, окончательно: лучше него уже не будет, и трогать
        // файл незачем
        if (cached is { IsFallback: false })
        {
            Log.DescriptionServedFromCache(_logger, media.FileUniqueId);
            return MarkReady(media, cached.Description);
        }

        // Попытка засчитывается до работы с файлом: если файл уронит процесс, после рестарта
        // счётчик уже будет записан
        var attempt = await _storage.RegisterMediaAttemptAsync(media.Id, cancellationToken);
        if (attempt is int.MaxValue)
        {
            // Вложение удалили вместе со старой историей - описывать нечего
            return false;
        }

        if (attempt > _options.MaxAttempts)
        {
            Log.AttemptsExhausted(_logger, chatId, context.Message.MessageId, media.FileUniqueId, _options.MaxAttempts);
            return cached is not null
                ? MarkReady(media, cached.Description)
                : MarkFailed(media);
        }

        // Пока попытки есть, временный сбой с самим файлом - повод попробовать его же в следующий
        // раз, а не соглашаться на превью: описание по одному кадру стало бы окончательным.
        // На последней попытке берём то, что есть
        var source = attempt < _options.MaxAttempts
            ? MediaPreparationSource.FileOrThumbnailOnPermanentFailure
            : MediaPreparationSource.FileOrThumbnail;
        var prepared = await _preparer.PrepareAsync(media, source, cancellationToken);
        if (prepared.IsFailed)
        {
            return SettleFailure(context, media, cached, prepared.IsTransientFailure, attempt);
        }

        if (cached is not null && prepared.Value.IsThumbnailFallback)
        {
            // Превью, с которого описание уже снято, гонять через модель второй раз незачем
            Log.DescriptionServedFromCache(_logger, media.FileUniqueId);
            return MarkReady(media, cached.Description);
        }

        var described = await DescribePreparedAsync(context, media, prepared.Value, cancellationToken);
        if (described.Status is MediaDescriptionStatus.PermanentFailure
            && !prepared.Value.IsThumbnailFallback
            && !string.IsNullOrEmpty(media.ThumbnailFileId))
        {
            // Сервер модели отказался от самого файла (не декодировал, не принял по размеру):
            // повтор дал бы тот же отказ, а статическое превью он, скорее всего, примет
            Log.FallingBackToThumbnail(_logger, chatId, context.Message.MessageId, media.FileUniqueId);
            prepared = await _preparer.PrepareAsync(media, MediaPreparationSource.ThumbnailOnly, cancellationToken);
            if (prepared.IsFailed)
            {
                return SettleFailure(context, media, cached, prepared.IsTransientFailure, attempt);
            }

            if (cached is not null)
            {
                Log.DescriptionServedFromCache(_logger, media.FileUniqueId);
                return MarkReady(media, cached.Description);
            }

            described = await DescribePreparedAsync(context, media, prepared.Value, cancellationToken);
        }

        if (described is { Status: MediaDescriptionStatus.Described, Description: { } description })
        {
            if (media.Kind is DbMediaKind.Sticker)
            {
                await _descriptionCache.StoreAsync(
                    chatId,
                    media.FileUniqueId,
                    description,
                    prepared.Value.IsThumbnailFallback,
                    cancellationToken);
            }

            return MarkReady(media, description);
        }

        if (described is { Status: MediaDescriptionStatus.Truncated, Description: { } truncated })
        {
            // Оборванное лимитом токенов описание не окончательно: в кэш оно не попадает, а
            // вложение ждёт следующей попытки. На последней берём то, что есть, - это лучше,
            // чем ничего
            if (attempt < _options.MaxAttempts)
            {
                Log.DescriptionDeferred(_logger, chatId, context.Message.MessageId, media.FileUniqueId, attempt, _options.MaxAttempts);
                return false;
            }

            return MarkReady(media, truncated);
        }

        return SettleFailure(
            context,
            media,
            cached,
            described.Status is not MediaDescriptionStatus.PermanentFailure,
            attempt);
    }

    /// <summary>
    ///     Неудача. Временная - вложение остаётся Pending до следующего прохода подчистки, пока
    ///     попытки не кончатся. Постоянная (или временная на последней попытке) - последнее слово:
    ///     описание из кэша, снятое когда-то с превью, если оно есть, иначе
    ///     <see cref="DbMediaRecognitionStatus.Failed" />.
    /// </summary>
    private bool SettleFailure(
        JobContext context,
        DbChatMessageMedia media,
        CachedMediaDescription? cached,
        bool isTransient,
        int attempt)
    {
        if (isTransient && attempt < _options.MaxAttempts)
        {
            Log.DescriptionDeferred(_logger, context.Message.ChatId, context.Message.MessageId, media.FileUniqueId, attempt, _options.MaxAttempts);
            return false;
        }

        if (cached is not null)
        {
            // Разглядеть заново не вышло: описание с превью хуже, чем хотелось бы, но лучше, чем ничего
            Log.DescriptionServedFromCache(_logger, media.FileUniqueId);
            return MarkReady(media, cached.Description);
        }

        Log.DescriptionFailed(_logger, context.Message.ChatId, context.Message.MessageId, media.FileUniqueId, isTransient);
        return MarkFailed(media);
    }

    private async Task<MediaDescriptionResult> DescribePreparedAsync(
        JobContext context,
        DbChatMessageMedia media,
        PreparedMedia prepared,
        CancellationToken cancellationToken)
    {
        // История нужна только самой модели: она грузится перед первым реальным запросом к ней
        // и одна на всё сообщение - вложение из кэша или неподдерживаемое её не требует
        var history = await context.GetHistoryAsync(cancellationToken);
        var request = new MediaDescriptionRequest(
            prepared,
            media.Kind,
            media.IsAnimated,
            context.RelatedText,
            history);
        return await _describer.DescribeAsync(request, cancellationToken);
    }

    private static bool MarkReady(DbChatMessageMedia media, string description)
    {
        // Обрезка не разрывает суррогатную пару: одиночную половину эмодзи на конце Npgsql не
        // сохранит, и вложение навсегда осталось бы Pending
        var sanitized = SurrogatePairSanitizer.SanitizeInvalidUtf16(description);
        media.ShortDescription = TextTruncation.Truncate(sanitized, MediaDescriptionLimits.ShortMaxLength);
        media.Status = DbMediaRecognitionStatus.Ready;
        return true;
    }

    private static bool MarkFailed(DbChatMessageMedia media)
    {
        media.Status = DbMediaRecognitionStatus.Failed;
        return true;
    }

    /// <summary>
    ///     Всё, что нужно для описания вложений одного сообщения: само сообщение, его подпись и
    ///     история чата до него, которая грузится не раньше, чем понадобится.
    /// </summary>
    private sealed class JobContext
    {
        private readonly string _botName;
        private readonly ITelegramMessageStorage _storage;
        private string? _history;
        private bool _historyLoaded;

        public JobContext(DbChatMessage message, ITelegramMessageStorage storage, string botName)
        {
            Message = message;
            _storage = storage;
            _botName = botName;
            RelatedText = (message.Caption ?? message.Text)?.Trim();
        }

        public DbChatMessage Message { get; }

        /// <summary>
        ///     Текст, с которым вложение пришло в чат.
        /// </summary>
        public string? RelatedText { get; }

        public async Task<string?> GetHistoryAsync(CancellationToken cancellationToken)
        {
            if (!_historyLoaded)
            {
                var history = await _storage.SelectContextMessagesBeforeAsync(
                    Message.ChatId,
                    Message.MessageId,
                    Message.Date,
                    cancellationToken);
                _history = ChatTranscriptBuilder.BuildTranscript(history, _botName);
                _historyLoaded = true;
            }

            return _history;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = $"{nameof(MediaRecognitionBackgroundService)} started with {{ChatsCount}} per-chat queues")]
        public static partial void BackgroundServiceStarted(ILogger logger, int chatsCount);

        [LoggerMessage(Level = LogLevel.Information, Message = $"{nameof(MediaRecognitionBackgroundService)} completed")]
        public static partial void BackgroundServiceCompleted(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Started media description worker for chat {ChatId}")]
        public static partial void ChatWorkerStarted(ILogger logger, long chatId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Completed media description worker for chat {ChatId}")]
        public static partial void ChatWorkerCompleted(ILogger logger, long chatId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Describing attachments of message {MessageId} in chat {ChatId}")]
        public static partial void HandlingJob(ILogger logger, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Described attachments of message {MessageId} in chat {ChatId}")]
        public static partial void HandledJob(ILogger logger, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to describe attachments of message {MessageId} in chat {ChatId}")]
        public static partial void JobFailed(ILogger logger, long chatId, int messageId, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Reused a cached description for file {FileUniqueId}")]
        public static partial void DescriptionServedFromCache(ILogger logger, string fileUniqueId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Attachment {FileUniqueId} of message {MessageId} in chat {ChatId} used up all {MaxAttempts} attempts, marking it failed without touching the file")]
        public static partial void AttemptsExhausted(ILogger logger, long chatId, int messageId, string fileUniqueId, int maxAttempts);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Model server rejected attachment {FileUniqueId} of message {MessageId} in chat {ChatId}, describing its thumbnail instead")]
        public static partial void FallingBackToThumbnail(ILogger logger, long chatId, int messageId, string fileUniqueId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Attachment {FileUniqueId} of message {MessageId} in chat {ChatId} is left for a later attempt (attempt {Attempt} of {MaxAttempts})")]
        public static partial void DescriptionDeferred(ILogger logger, long chatId, int messageId, string fileUniqueId, int attempt, int maxAttempts);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Gave up describing attachment {FileUniqueId} of message {MessageId} in chat {ChatId}, transient failure: {IsTransient}")]
        public static partial void DescriptionFailed(ILogger logger, long chatId, int messageId, string fileUniqueId, bool isTransient);

        [LoggerMessage(Level = LogLevel.Information, Message = "Requeued {RequeuedCount} message(s) with attachments left unfinished")]
        public static partial void UnfinishedMediaRequeued(ILogger logger, int requeuedCount);

        [LoggerMessage(Level = LogLevel.Information, Message = "{DeferredCount} message(s) with attachments left unfinished did not fit into full queues, the next sweep will retry")]
        public static partial void UnfinishedMediaDeferred(ILogger logger, int deferredCount);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to sweep messages with attachments left unfinished")]
        public static partial void SweepFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Unknown exception in media description worker of chat {ChatId}")]
        public static partial void UnknownException(ILogger logger, long chatId, Exception exception);
    }
}

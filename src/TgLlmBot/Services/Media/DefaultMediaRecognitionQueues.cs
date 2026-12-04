using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Per-chat очереди описания вложений на bounded-каналах.
/// </summary>
/// <remarks>
///     <para>
///         Постановка в очередь никогда не ждёт: приём сообщений не должен вставать из-за того,
///         что модель не успевает описывать картинки, - лучше потерять описание, чем долго отвечать.
///         Поэтому задание пишется только через <see cref="ChannelWriter{T}.TryWrite" />, а сам
///         канал создаётся в режиме <see cref="BoundedChannelFullMode.Wait" />: в нём на полной
///         очереди <see cref="ChannelWriter{T}.TryWrite" /> честно возвращает <see langword="false" />.
///     </para>
///     <para>
///         Режимы с отбрасыванием (<see cref="BoundedChannelFullMode.DropWrite" /> и прочие
///         <c>Drop*</c>) тут не годятся: в них <see cref="ChannelWriter{T}.TryWrite" /> возвращает
///         <see langword="true" /> и для задания, которое канал тут же выбросил. Подчистка считала
///         бы такое сообщение стоящим в очереди и больше никогда его не подбирала.
///     </para>
/// </remarks>
public partial class DefaultMediaRecognitionQueues : IMediaRecognitionQueues
{
    private readonly int _capacityPerChat;
    private readonly ILogger<DefaultMediaRecognitionQueues> _logger;
    private readonly FrozenDictionary<long, Channel<MediaRecognitionJob>> _queues;
    private volatile bool _completed;

    public DefaultMediaRecognitionQueues(
        DefaultMediaRecognitionQueuesOptions options,
        ILogger<DefaultMediaRecognitionQueues> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _capacityPerChat = options.CapacityPerChat;
        var queues = new Dictionary<long, Channel<MediaRecognitionJob>>(options.ChatIds.Count);
        var readers = new Dictionary<long, ChannelReader<MediaRecognitionJob>>(options.ChatIds.Count);
        foreach (var chatId in options.ChatIds)
        {
            var queue = CreateChatQueue(options.CapacityPerChat);
            queues.Add(chatId, queue);
            readers.Add(chatId, queue.Reader);
        }

        _queues = queues.ToFrozenDictionary();
        Readers = readers.ToFrozenDictionary();
    }

    public IReadOnlyDictionary<long, ChannelReader<MediaRecognitionJob>> Readers { get; }

    public bool TryEnqueue(long chatId, MediaRecognitionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!_queues.TryGetValue(chatId, out var queue))
        {
            return false;
        }

        if (queue.Writer.TryWrite(job))
        {
            Log.JobEnqueued(_logger, chatId, job.MessageId);
            return true;
        }

        // Очередь полна или уже завершена: задание не ставится и места не ждёт. В базе вложение
        // остаётся Pending, и его подберёт следующий проход подчистки
        if (!_completed)
        {
            Log.QueueFull(_logger, chatId, job.MessageId, _capacityPerChat);
        }

        return false;
    }

    public void Complete()
    {
        _completed = true;
        foreach (var queue in _queues.Values)
        {
            queue.Writer.TryComplete();
        }
    }

    private static Channel<MediaRecognitionJob> CreateChatQueue(int capacity)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            // Wait, но писать только через TryWrite: на полной очереди он не ждёт и не отбрасывает
            // молча, а возвращает false (см. remarks класса)
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        };
        return Channel.CreateBounded<MediaRecognitionJob>(options);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Enqueued attachments of message {MessageId} of chat {ChatId} for background description")]
        public static partial void JobEnqueued(ILogger logger, long chatId, int messageId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Media description queue of chat {ChatId} is full ({Capacity}), message {MessageId} is not enqueued and will be picked up by the sweep")]
        public static partial void QueueFull(ILogger logger, long chatId, int messageId, int capacity);
    }
}

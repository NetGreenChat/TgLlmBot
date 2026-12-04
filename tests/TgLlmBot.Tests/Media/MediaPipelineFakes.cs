using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using Telegram.Bot.Types;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Models;
using TgLlmBot.Services.DataAccess.MediaDescriptions;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Descriptions;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

/// <summary>
///     Хранилище истории в памяти - ровно то, что нужно фоновому распознаванию. Отдаёт копии строк,
///     а меняется только через <see cref="UpdateMediaAsync" /> и <see cref="RegisterMediaAttemptAsync" />,
///     как настоящая база.
/// </summary>
internal sealed class InMemoryMessageStorage : ITelegramMessageStorage
{
    private readonly Lock _lock = new();
    private readonly List<DbChatMessage> _messages = [];
    private int _contextQueries;

    public int ContextQueries => Volatile.Read(ref _contextQueries);

    public int PendingCount
    {
        get
        {
            lock (_lock)
            {
                return _messages.SelectMany(static x => x.Media).Count(static x => x.Status is DbMediaRecognitionStatus.Pending);
            }
        }
    }

    public DbChatMessageMedia AddMessage(long chatId, int messageId, DbChatMessageMedia media, string? caption = null)
    {
        lock (_lock)
        {
            var message = new DbChatMessage
            {
                Id = Guid.NewGuid(),
                ChatId = chatId,
                MessageId = messageId,
                Date = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(messageId),
                Caption = caption
            };
            media.Id = Guid.NewGuid();
            media.ChatMessageId = message.Id;
            media.Order = 1;
            message.Media.Add(media);
            _messages.Add(message);
            return media;
        }
    }

    public DbChatMessageMedia GetMedia(Guid mediaId)
    {
        lock (_lock)
        {
            return Copy(_messages.SelectMany(static x => x.Media).Single(x => x.Id == mediaId));
        }
    }

    public Task<DbChatMessage[]> SelectMessagesWithUnfinishedMediaAsync(IReadOnlyCollection<long> chatIds, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_messages
                .Where(x => chatIds.Contains(x.ChatId) && x.Media.Any(static m => m.Status is DbMediaRecognitionStatus.Pending))
                .OrderBy(static x => x.Date)
                .Select(Copy)
                .ToArray());
        }
    }

    public Task<DbChatMessage?> SelectMessageByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var message = _messages.SingleOrDefault(x => x.Id == id);
            return Task.FromResult(message is null ? null : Copy(message));
        }
    }

    public Task<int> RegisterMediaAttemptAsync(Guid mediaId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var media = _messages.SelectMany(static x => x.Media).SingleOrDefault(x => x.Id == mediaId);
            if (media is null)
            {
                return Task.FromResult(int.MaxValue);
            }

            media.Attempts++;
            return Task.FromResult(media.Attempts);
        }
    }

    public Task UpdateMediaAsync(DbChatMessageMedia[] media, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            foreach (var item in media)
            {
                var stored = _messages.SelectMany(static x => x.Media).Single(x => x.Id == item.Id);
                stored.Status = item.Status;
                stored.ShortDescription = item.ShortDescription;
            }
        }

        return Task.CompletedTask;
    }

    public Task<DbChatMessage[]> SelectContextMessagesBeforeAsync(long chatId, int messageId, DateTime date, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _contextQueries);
        return Task.FromResult(Array.Empty<DbChatMessage>());
    }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, AppliedCustomPrompt customPrompt, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectContextMessagesAsync(Message message, CancellationToken cancellationToken)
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

    public Task<DbChatMessage[]> SelectMessagesAsync(long chatId, IReadOnlyCollection<int> messageIds, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<DbChatMessage[]> SelectMediaGroupMessagesAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    private static DbChatMessage Copy(DbChatMessage source)
    {
        var copy = new DbChatMessage
        {
            Id = source.Id,
            ChatId = source.ChatId,
            MessageId = source.MessageId,
            Date = source.Date,
            Caption = source.Caption,
            Text = source.Text
        };
        foreach (var media in source.Media)
        {
            copy.Media.Add(Copy(media));
        }

        return copy;
    }

    private static DbChatMessageMedia Copy(DbChatMessageMedia source)
    {
        return new()
        {
            Id = source.Id,
            ChatMessageId = source.ChatMessageId,
            Order = source.Order,
            Kind = source.Kind,
            FileUniqueId = source.FileUniqueId,
            DownloadFileId = source.DownloadFileId,
            ThumbnailFileId = source.ThumbnailFileId,
            IsAnimated = source.IsAnimated,
            FileSize = source.FileSize,
            Attempts = source.Attempts,
            Status = source.Status,
            ShortDescription = source.ShortDescription
        };
    }
}

/// <summary>
///     Подготовщик, который ничего не качает: отвечает тем, что скажет тест.
/// </summary>
internal sealed class ScriptedMediaPreparer : IMediaPreparer
{
    private readonly Func<DbChatMessageMedia, MediaPreparationSource, MediaOperationResult<PreparedMedia>> _prepare;
    private int _calls;

    public ScriptedMediaPreparer(Func<DbChatMessageMedia, MediaPreparationSource, MediaOperationResult<PreparedMedia>>? prepare = null)
    {
        _prepare = prepare ?? (static (_, source) => MediaOperationResult<PreparedMedia>.Success(source is MediaPreparationSource.ThumbnailOnly
            ? PreparedMedia.ThumbnailImage([1, 2, 3], "image/jpeg")
            : PreparedMedia.Image([1, 2, 3], "image/png")));
    }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<MediaPreparationSource> Sources { get; } = new();

    public async Task<Result<PreparedMedia>> PrepareAsync(DbChatMessageMedia media, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(media, MediaPreparationSource.FileOrThumbnail, cancellationToken);
        return prepared.IsFailed ? Result<PreparedMedia>.Fail() : Result<PreparedMedia>.Success(prepared.Value);
    }

    public Task<MediaOperationResult<PreparedMedia>> PrepareAsync(DbChatMessageMedia media, MediaPreparationSource source, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        Sources.Enqueue(source);
        return Task.FromResult(_prepare(media, source));
    }
}

/// <summary>
///     Описатель, который отвечает тем, что скажет тест, и при желании ждёт разрешения.
/// </summary>
internal sealed class ScriptedMediaDescriber : IMediaDescriber
{
    private readonly Func<MediaDescriptionRequest, int, MediaDescriptionResult> _describe;
    private readonly Task _gate;
    private int _calls;

    public ScriptedMediaDescriber(Func<MediaDescriptionRequest, int, MediaDescriptionResult>? describe = null, Task? gate = null)
    {
        _describe = describe ?? (static (_, _) => MediaDescriptionResult.Described("описание"));
        _gate = gate ?? Task.CompletedTask;
    }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<MediaDescriptionRequest> Requests { get; } = new();

    public async Task<MediaDescriptionResult> DescribeAsync(MediaDescriptionRequest request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        Requests.Enqueue(request);
        await _gate.WaitAsync(cancellationToken);
        return _describe(request, call);
    }
}

/// <summary>
///     Кэш описаний в памяти с журналом записей.
/// </summary>
internal sealed class InMemoryDescriptionCache : IMediaDescriptionCache
{
    private readonly ConcurrentDictionary<(long ChatId, string FileUniqueId), CachedMediaDescription> _entries = new();

    public ConcurrentQueue<(long ChatId, string FileUniqueId, string Description, bool IsFallback)> Stored { get; } = new();

    public void Put(long chatId, string fileUniqueId, string description, bool isFallback)
    {
        _entries[(chatId, fileUniqueId)] = new(description, isFallback);
    }

    public Task<Result<CachedMediaDescription>> TryGetAsync(long chatId, string fileUniqueId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_entries.TryGetValue((chatId, fileUniqueId), out var cached)
            ? Result<CachedMediaDescription>.Success(cached)
            : Result<CachedMediaDescription>.Fail());
    }

    public Task StoreAsync(long chatId, string fileUniqueId, string description, bool isFallback, CancellationToken cancellationToken)
    {
        Stored.Enqueue((chatId, fileUniqueId, description, isFallback));
        _entries.AddOrUpdate(
            (chatId, fileUniqueId),
            _ => new(description, isFallback),
            (_, existing) => existing.IsFallback && !isFallback ? new(description, false) : existing);
        return Task.CompletedTask;
    }
}

/// <summary>
///     Управляемые часы, которые знают, сколько таймеров на них завели: по этому видно, что
///     фоновый цикл дошёл до своей паузы и сдвиг часов его разбудит.
/// </summary>
internal sealed class ObservableFakeTime : TimeProvider
{
    private readonly FakeTimeProvider _inner = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private int _timersCreated;

    public int TimersCreated => Volatile.Read(ref _timersCreated);

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public void Advance(TimeSpan delta)
    {
        _inner.Advance(delta);
    }

    public override DateTimeOffset GetUtcNow()
    {
        return _inner.GetUtcNow();
    }

    public override long GetTimestamp()
    {
        return _inner.GetTimestamp();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = _inner.CreateTimer(callback, state, dueTime, period);
        Interlocked.Increment(ref _timersCreated);
        return timer;
    }
}

internal static class Eventually
{
    /// <summary>
    ///     Ждёт по реальным часам, пока условие не выполнится: фоновые воркеры живут в своих потоках.
    /// </summary>
    public static async Task TrueAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        if (!await WithinAsync(condition, timeout ?? TimeSpan.FromSeconds(10)))
        {
            Assert.Fail("Condition was not met in time.");
        }
    }

    /// <summary>
    ///     То же, но без падения: <see langword="false" />, если условие так и не выполнилось.
    /// </summary>
    public static async Task<bool> WithinAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        return true;
    }
}

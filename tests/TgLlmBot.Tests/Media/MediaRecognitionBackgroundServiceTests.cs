using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.BackgroundServices;
using TgLlmBot.Configuration.Options.Llm;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm.Descriptions;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class MediaRecognitionBackgroundServiceTests
{
    private const int MaxAttempts = 3;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(5);

    private static readonly long[] BothChats = [1, 2];

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte) 'J', (byte) 'F', (byte) 'I', (byte) 'F', 0, 1, 1, 0xFF, 0xD9];

    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte) 'f', (byte) 't', (byte) 'y', (byte) 'p', (byte) 'i', (byte) 's', (byte) 'o', (byte) 'm'];

    [Fact]
    public async Task Sweep_PicksUpJobsThatDidNotFitIntoFullQueue()
    {
        var storage = new InMemoryMessageStorage();
        var media = Enumerable.Range(1, 10)
            .Select(messageId => storage.AddMessage(1, messageId, Photo($"photo-{messageId}")))
            .ToArray();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var describer = new ScriptedMediaDescriber(gate: gate.Task);
        using var harness = new Harness(storage, describer: describer, queueCapacity: 2);
        await harness.StartAsync();

        // Первое описание держим, пока первый проход подчистки не разложит задания по очереди на
        // два места: большая часть сообщений в неё не встанет
        await harness.WaitForSweepPauseAsync();
        await Eventually.TrueAsync(() => describer.Calls is 1);
        gate.SetResult();
        Assert.True(storage.PendingCount >= 7);

        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        // Не вставшее в очередь подобрали следующие проходы - и каждое вложение описано ровно один раз
        Assert.Equal(10, describer.Calls);
        Assert.All(media, x => Assert.Equal(DbMediaRecognitionStatus.Ready, storage.GetMedia(x.Id).Status));
        Assert.All(media, x => Assert.Equal(1, storage.GetMedia(x.Id).Attempts));
    }

    [Fact]
    public async Task Sweep_DoesNotDuplicateJobsQueuedAtIntake()
    {
        var storage = new InMemoryMessageStorage();
        var first = storage.AddMessage(1, 1, Photo("first"));
        var second = storage.AddMessage(1, 2, Photo("second"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var describer = new ScriptedMediaDescriber(
            static (_, call) => call is 1 ? MediaDescriptionResult.Described("первое") : MediaDescriptionResult.TransientFailure(),
            gate.Task);
        using var harness = new Harness(storage, describer: describer);
        // Как при приёме сообщений: задания ставит диспетчер, подчистка о них не знает
        Assert.True(harness.Queues.TryEnqueue(1, new(await LoadMessageAsync(storage, first))));
        Assert.True(harness.Queues.TryEnqueue(1, new(await LoadMessageAsync(storage, second))));
        await harness.StartAsync();

        // Первый проход подчистки проходит, пока первое задание в работе, а второе ждёт
        await harness.WaitForSweepPauseAsync();
        gate.SetResult();
        await Eventually.TrueAsync(() => describer.Calls is 2);

        // Копии второго задания нет: после временного сбоя следующая попытка - на следующем
        // проходе, а не сразу вслед за первой
        Assert.False(await Eventually.WithinAsync(() => describer.Calls > 2, TimeSpan.FromMilliseconds(500)));
        Assert.Equal(1, storage.GetMedia(second.Id).Attempts);
        Assert.Equal(DbMediaRecognitionStatus.Pending, storage.GetMedia(second.Id).Status);
        await harness.SweepUntilAsync(() => storage.GetMedia(second.Id).Attempts is 2);
        await harness.StopAsync();
        Assert.Equal(1, storage.GetMedia(first.Id).Attempts);
        Assert.Equal(DbMediaRecognitionStatus.Ready, storage.GetMedia(first.Id).Status);
    }

    [Fact]
    public async Task ExhaustedAttempts_MarkFailedWithoutTouchingFile()
    {
        var storage = new InMemoryMessageStorage();
        var photo = Photo("photo");
        photo.Attempts = MaxAttempts;
        var media = storage.AddMessage(1, 1, photo);
        using var harness = new Harness(storage);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        Assert.Equal(DbMediaRecognitionStatus.Failed, storage.GetMedia(media.Id).Status);
        Assert.Equal(0, harness.Preparer.Calls);
        Assert.Equal(0, harness.Describer.Calls);
    }

    [Fact]
    public async Task ExhaustedAttempts_FallBackToCachedThumbnailDescription()
    {
        var storage = new InMemoryMessageStorage();
        var sticker = Sticker("sticker");
        sticker.Attempts = MaxAttempts;
        var media = storage.AddMessage(1, 1, sticker);
        var cache = new InMemoryDescriptionCache();
        cache.Put(1, "sticker", "описание по превью", true);
        using var harness = new Harness(storage, cache: cache);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("описание по превью", stored.ShortDescription);
        Assert.Equal(0, harness.Preparer.Calls);
    }

    [Fact]
    public async Task TransientFailure_KeepsPendingUntilAttemptsRunOut()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Photo("photo"));
        var describer = new ScriptedMediaDescriber(static (_, _) => MediaDescriptionResult.TransientFailure());
        using var harness = new Harness(storage, describer: describer);
        await harness.StartAsync();

        // vLLM перезапускается: попытка не удалась, но вложение не Failed - его повторит следующий
        // проход подчистки (до которого оно иначе бы и не дошло)
        await Eventually.TrueAsync(() => describer.Calls is 1);
        await harness.SweepUntilAsync(() => describer.Calls is 2);
        Assert.Equal(DbMediaRecognitionStatus.Pending, storage.GetMedia(media.Id).Status);
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);

        // Попытки кончились: больше вложение не трогают
        await harness.NextSweepAsync();
        await harness.WaitForSweepPauseAsync();
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Failed, stored.Status);
        Assert.Equal(MaxAttempts, stored.Attempts);
        Assert.Equal(MaxAttempts, describer.Calls);
    }

    [Fact]
    public async Task TransientFailure_SucceedsOnNextSweep()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Photo("photo"));
        var describer = new ScriptedMediaDescriber(static (_, call) => call is 1
            ? MediaDescriptionResult.TransientFailure()
            : MediaDescriptionResult.Described("со второго раза"));
        using var harness = new Harness(storage, describer: describer);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => describer.Calls is 1);
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("со второго раза", stored.ShortDescription);
        Assert.Equal(2, stored.Attempts);
    }

    [Fact]
    public async Task PermanentFailure_FallsBackToThumbnail()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Sticker("sticker"));
        // Сервер модели отказался от самого файла (400 video decode error), а превью принял
        var describer = new ScriptedMediaDescriber(static (request, _) => request.Media.IsThumbnailFallback
            ? MediaDescriptionResult.Described("описание по превью")
            : MediaDescriptionResult.PermanentFailure());
        var cache = new InMemoryDescriptionCache();
        using var harness = new Harness(storage, describer: describer, cache: cache);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("описание по превью", stored.ShortDescription);
        Assert.Equal(
            new[] { MediaPreparationSource.FileOrThumbnailOnPermanentFailure, MediaPreparationSource.ThumbnailOnly },
            harness.Preparer.Sources.ToArray());
        // Описание с превью кэшируется как неокончательное
        var entry = Assert.Single(cache.Stored);
        Assert.True(entry.IsFallback);
    }

    [Fact]
    public async Task TransientMainFileFailure_IsRetriedBeforeSettlingForThumbnail()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, VideoWithThumbnail());
        // Telegram на основном файле сбоит (5xx, сеть), превью отдаёт
        var downloader = new FlakyDownloader(static (fileId, _) => fileId is "video-file"
            ? MediaOperationResult<DownloadedMedia>.TransientFailure()
            : Downloaded(Jpeg, MediaFormat.Jpeg));
        var describer = new ScriptedMediaDescriber(static (request, _) => MediaDescriptionResult.Described(request.Media.IsThumbnailFallback ? "один кадр" : "всё видео"));
        using var harness = new Harness(storage, describer: describer, mediaPreparer: CreateRealPreparer(downloader));
        await harness.StartAsync();

        // Первые попытки не соглашаются на превью: описание по нему стало бы окончательным
        await Eventually.TrueAsync(() => storage.GetMedia(media.Id).Attempts is 1);
        await harness.SweepUntilAsync(() => storage.GetMedia(media.Id).Attempts is 2);
        Assert.Equal(DbMediaRecognitionStatus.Pending, storage.GetMedia(media.Id).Status);
        Assert.Equal(0, describer.Calls);
        Assert.DoesNotContain("thumbnail-file", downloader.Requested);

        // На последней попытке берётся то, что есть
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("один кадр", stored.ShortDescription);
        Assert.Equal(MaxAttempts, stored.Attempts);
    }

    [Fact]
    public async Task TransientMainFileFailure_GetsFullDescriptionOnceFileDownloads()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, VideoWithThumbnail());
        var downloader = new FlakyDownloader(static (fileId, call) => fileId is "video-file"
            ? call is 1 ? MediaOperationResult<DownloadedMedia>.TransientFailure() : Downloaded(Mp4, MediaFormat.Mp4)
            : Downloaded(Jpeg, MediaFormat.Jpeg));
        var describer = new ScriptedMediaDescriber(static (request, _) => MediaDescriptionResult.Described(request.Media.IsThumbnailFallback ? "один кадр" : "всё видео"));
        using var harness = new Harness(storage, describer: describer, mediaPreparer: CreateRealPreparer(downloader));
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.GetMedia(media.Id).Attempts is 1);
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("всё видео", stored.ShortDescription);
        Assert.Equal(2, stored.Attempts);
        Assert.DoesNotContain("thumbnail-file", downloader.Requested);
    }

    [Fact]
    public async Task PermanentFailure_WithoutThumbnailMarksFailed()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Photo("photo"));
        var describer = new ScriptedMediaDescriber(static (_, _) => MediaDescriptionResult.PermanentFailure());
        using var harness = new Harness(storage, describer: describer);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        Assert.Equal(DbMediaRecognitionStatus.Failed, storage.GetMedia(media.Id).Status);
        Assert.Equal(1, describer.Calls);
    }

    [Fact]
    public async Task TruncatedDescription_IsNotCachedAndNotFinalUntilLastAttempt()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Sticker("sticker"));
        var describer = new ScriptedMediaDescriber(static (_, _) => MediaDescriptionResult.Truncated("оборванное описа"));
        var cache = new InMemoryDescriptionCache();
        using var harness = new Harness(storage, describer: describer, cache: cache);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => describer.Calls is 1);
        await harness.SweepUntilAsync(() => describer.Calls is 2);
        Assert.Equal(DbMediaRecognitionStatus.Pending, storage.GetMedia(media.Id).Status);
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();

        // На последней попытке берём то, что есть, но в кэш оборванное не попадает никогда
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        Assert.Equal("оборванное описа", stored.ShortDescription);
        Assert.Equal(MaxAttempts, describer.Calls);
        Assert.Empty(cache.Stored);
    }

    [Fact]
    public async Task Description_IsTruncatedWithoutBreakingEmoji()
    {
        var storage = new InMemoryMessageStorage();
        var media = storage.AddMessage(1, 1, Photo("photo"));
        // Эмодзи начинается ровно на последнем символе потолка: обрезка по char оставила бы
        // одиночную половину суррогатной пары, которую Npgsql не сохранит
        var longDescription = new string('а', MediaDescriptionLimits.ShortMaxLength - 1) + "😀" + " хвост";
        var describer = new ScriptedMediaDescriber((_, _) => MediaDescriptionResult.Described(longDescription));
        using var harness = new Harness(storage, describer: describer);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        var stored = storage.GetMedia(media.Id);
        Assert.Equal(DbMediaRecognitionStatus.Ready, stored.Status);
        var description = Assert.IsType<string>(stored.ShortDescription);
        Assert.True(description.Length <= MediaDescriptionLimits.ShortMaxLength);
        Assert.EndsWith("а…", description, StringComparison.Ordinal);
        Assert.DoesNotContain('�', description);
        // Строгий UTF-8 (как у Npgsql) одиночную половину суррогатной пары не пропустит
        var strictUtf8 = new UTF8Encoding(false, true);
        Assert.Equal(description, strictUtf8.GetString(strictUtf8.GetBytes(description)));
    }

    [Fact]
    public async Task History_IsLoadedOnlyForRealModelCalls()
    {
        var storage = new InMemoryMessageStorage();
        // Готовое описание стикера в кэше и вложение, которое модель не видит, - истории не требуют
        var staticSticker = Sticker("cached-sticker");
        staticSticker.IsAnimated = false;
        var cached = storage.AddMessage(1, 1, staticSticker);
        var unsupported = storage.AddMessage(1, 2, new()
        {
            Kind = DbMediaKind.Video,
            FileUniqueId = "video",
            DownloadFileId = "video-file",
            IsAnimated = true,
            Status = DbMediaRecognitionStatus.Pending
        });
        var cache = new InMemoryDescriptionCache();
        cache.Put(1, "cached-sticker", "готовое описание", false);
        using var harness = new Harness(storage, cache: cache, capabilities: Capabilities(image: true, video: false));
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        Assert.Equal(0, storage.ContextQueries);
        Assert.Equal(0, harness.Preparer.Calls);
        Assert.Equal(DbMediaRecognitionStatus.Ready, storage.GetMedia(cached.Id).Status);
        Assert.Equal(DbMediaRecognitionStatus.Unsupported, storage.GetMedia(unsupported.Id).Status);

        // А вот реальное описание без истории не обходится
        var photo = storage.AddMessage(1, 3, Photo("photo"));
        await harness.SweepUntilAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        Assert.Equal(1, storage.ContextQueries);
        Assert.Equal(DbMediaRecognitionStatus.Ready, storage.GetMedia(photo.Id).Status);
    }

    [Fact]
    public async Task StickerDescriptions_AreCachedPerChat()
    {
        var storage = new InMemoryMessageStorage();
        storage.AddMessage(1, 1, Sticker("same-sticker"));
        storage.AddMessage(2, 1, Sticker("same-sticker"));
        var cache = new InMemoryDescriptionCache();
        var describer = new ScriptedMediaDescriber(static (_, call) => MediaDescriptionResult.Described($"описание {call}"));
        using var harness = new Harness(storage, describer: describer, cache: cache, chatIds: BothChats);
        await harness.StartAsync();

        await Eventually.TrueAsync(() => storage.PendingCount is 0);
        await harness.StopAsync();
        // Тот же стикер в другом чате описывается заново: описание снято с оглядкой на историю своего чата
        Assert.Equal(2, describer.Calls);
        Assert.Equal(BothChats, cache.Stored.Select(static x => x.ChatId).Order().ToArray());
        Assert.All(cache.Stored, static x => Assert.Equal("same-sticker", x.FileUniqueId));
    }

    private static DbChatMessageMedia VideoWithThumbnail()
    {
        return new()
        {
            Kind = DbMediaKind.Video,
            FileUniqueId = "video",
            DownloadFileId = "video-file",
            ThumbnailFileId = "thumbnail-file",
            IsAnimated = true,
            FileSize = 1000,
            Status = DbMediaRecognitionStatus.Pending
        };
    }

    private static MediaOperationResult<DownloadedMedia> Downloaded(byte[] content, MediaFormat format)
    {
        return MediaOperationResult<DownloadedMedia>.Success(new(content, format));
    }

    /// <summary>
    ///     Настоящий подготовщик поверх скачивания, которое отвечает, как скажет тест.
    /// </summary>
    private static DefaultMediaPreparer CreateRealPreparer(ITelegramMediaDownloader downloader)
    {
        var renderer = new DefaultAnimatedStickerRenderer(
            new DefaultAnimatedStickerRendererOptions(TimeSpan.FromSeconds(30)),
            TimeProvider.System,
            NullLogger<DefaultAnimatedStickerRenderer>.Instance);
        return new(downloader, renderer, Capabilities(image: true, video: true), NullLogger<DefaultMediaPreparer>.Instance);
    }

    private static async Task<DbChatMessage> LoadMessageAsync(InMemoryMessageStorage storage, DbChatMessageMedia media)
    {
        return await storage.SelectMessageByIdAsync(media.ChatMessageId, TestContext.Current.CancellationToken)
               ?? throw new InvalidOperationException("Message is not stored.");
    }

    private static DbChatMessageMedia Photo(string fileUniqueId)
    {
        return new()
        {
            Kind = DbMediaKind.Photo,
            FileUniqueId = fileUniqueId,
            DownloadFileId = fileUniqueId + "-file",
            Status = DbMediaRecognitionStatus.Pending
        };
    }

    private static DbChatMessageMedia Sticker(string fileUniqueId)
    {
        return new()
        {
            Kind = DbMediaKind.Sticker,
            FileUniqueId = fileUniqueId,
            DownloadFileId = fileUniqueId + "-file",
            ThumbnailFileId = fileUniqueId + "-thumbnail",
            IsAnimated = true,
            Status = DbMediaRecognitionStatus.Pending
        };
    }

    private static LlmCapabilitiesConfiguration Capabilities(bool image, bool video)
    {
        return LlmCapabilitiesConfiguration.Convert(new()
        {
            Image = image,
            Video = video
        });
    }

    /// <summary>
    ///     Скачивание, которое отвечает, как скажет тест, - по идентификатору файла и номеру
    ///     обращения к нему.
    /// </summary>
    private sealed class FlakyDownloader(Func<string, int, MediaOperationResult<DownloadedMedia>> download) : ITelegramMediaDownloader
    {
        private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<string> _requested = new();

        public string[] Requested => [.. _requested];

        public Task<MediaOperationResult<DownloadedMedia>> DownloadAsync(string fileId, CancellationToken cancellationToken)
        {
            _requested.Enqueue(fileId);
            var call = _calls.AddOrUpdate(fileId, 1, static (_, previous) => previous + 1);
            return Task.FromResult(download(fileId, call));
        }
    }

    /// <summary>
    ///     Фоновый сервис со всеми зависимостями в памяти и управляемыми часами.
    /// </summary>
    private sealed class Harness : IDisposable
    {
        private readonly MediaRecognitionBackgroundService _service;
        private int _sweeps;

        public Harness(
            InMemoryMessageStorage storage,
            ScriptedMediaPreparer? preparer = null,
            ScriptedMediaDescriber? describer = null,
            InMemoryDescriptionCache? cache = null,
            LlmCapabilitiesConfiguration? capabilities = null,
            int queueCapacity = 200,
            long[]? chatIds = null,
            IMediaPreparer? mediaPreparer = null)
        {
            Preparer = preparer ?? new ScriptedMediaPreparer();
            Describer = describer ?? new ScriptedMediaDescriber();
            Queues = new(
                new(new HashSet<long>(chatIds ?? [1]), queueCapacity),
                NullLogger<DefaultMediaRecognitionQueues>.Instance);
            _service = new(
                new(SweepInterval, "bot", MaxAttempts),
                Time,
                Queues,
                mediaPreparer ?? Preparer,
                Describer,
                cache ?? new InMemoryDescriptionCache(),
                storage,
                capabilities ?? Capabilities(image: true, video: true),
                NullLogger<MediaRecognitionBackgroundService>.Instance);
        }

        public ObservableFakeTime Time { get; } = new();

        public DefaultMediaRecognitionQueues Queues { get; }

        public ScriptedMediaPreparer Preparer { get; }

        public ScriptedMediaDescriber Describer { get; }

        public Task StartAsync()
        {
            // Первый проход подчистки идёт сразу при старте
            _sweeps = 1;
            return _service.StartAsync(TestContext.Current.CancellationToken);
        }

        /// <summary>
        ///     Ждёт, пока текущий проход подчистки закончится и она встанет на паузу.
        /// </summary>
        public Task WaitForSweepPauseAsync()
        {
            // Каждый проход заканчивается паузой - таймером на управляемых часах
            var passes = _sweeps;
            return Eventually.TrueAsync(() => Time.TimersCreated >= passes);
        }

        /// <summary>
        ///     Будит подчистку на следующий проход: сдвиг часов сработает, только когда она уже на паузе.
        /// </summary>
        public async Task NextSweepAsync()
        {
            await WaitForSweepPauseAsync();
            Time.Advance(SweepInterval);
            _sweeps++;
        }

        /// <summary>
        ///     Будит подчистку раз за разом, пока не выполнится условие. Проход, пришедшийся на
        ///     момент, когда задание по сообщению ещё дорабатывает, сообщение законно пропускает -
        ///     его подберёт следующий.
        /// </summary>
        public async Task SweepUntilAsync(Func<bool> condition)
        {
            for (var pass = 0; pass < 20; pass++)
            {
                await NextSweepAsync();
                if (await Eventually.WithinAsync(condition, TimeSpan.FromMilliseconds(500)))
                {
                    return;
                }
            }

            Assert.Fail("Condition was not met after 20 sweeps.");
        }

        public Task StopAsync()
        {
            return _service.StopAsync(TestContext.Current.CancellationToken);
        }

        public void Dispose()
        {
            _service.Dispose();
        }
    }
}

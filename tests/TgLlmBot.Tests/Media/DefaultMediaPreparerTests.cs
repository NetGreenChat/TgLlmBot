using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Configuration.Options.Llm;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultMediaPreparerTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte) 'J', (byte) 'F', (byte) 'I', (byte) 'F', 0, 1, 1, 0xFF, 0xD9];

    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte) 'f', (byte) 't', (byte) 'y', (byte) 'p', (byte) 'i', (byte) 's', (byte) 'o', (byte) 'm'];

    [Fact]
    public async Task PrepareAsync_SkipsFileThatBotApiWillNotServe()
    {
        var downloader = new ScriptedDownloader(("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);
        var media = Video(fileSize: TelegramFileLimits.MaxDownloadBytes + 1L);

        var prepared = await preparer.PrepareAsync(media, MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        // Больше 20 МБ Bot API не отдаёт: getFile на такой файл и звать незачем, сразу превью
        Assert.False(prepared.IsFailed);
        Assert.True(prepared.Value.IsThumbnailFallback);
        Assert.Equal("thumbnail", Assert.Single(downloader.Requested));
    }

    [Fact]
    public async Task PrepareAsync_DownloadsFileWithinBotApiLimit()
    {
        var downloader = new ScriptedDownloader(("video", Downloaded(Mp4, MediaFormat.Mp4)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: TelegramFileLimits.MaxDownloadBytes), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.Equal(PreparedMediaKind.VideoFile, prepared.Value.Kind);
        Assert.Equal("data:video/mp4;base64," + Convert.ToBase64String(Mp4), prepared.Value.DataUrl);
        Assert.Equal("video", Assert.Single(downloader.Requested));
    }

    [Fact]
    public async Task PrepareAsync_ReportsTransientFailureWhenTelegramIsUnavailable()
    {
        var downloader = new ScriptedDownloader(
            ("video", MediaOperationResult<DownloadedMedia>.TransientFailure()),
            ("thumbnail", MediaOperationResult<DownloadedMedia>.TransientFailure()));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.True(prepared.IsFailed);
        Assert.True(prepared.IsTransientFailure);
    }

    [Fact]
    public async Task PrepareAsync_ReportsPermanentFailureWhenNothingIsShowable()
    {
        var downloader = new ScriptedDownloader(
            ("video", MediaOperationResult<DownloadedMedia>.PermanentFailure()),
            ("thumbnail", MediaOperationResult<DownloadedMedia>.PermanentFailure()));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.True(prepared.IsFailed);
        Assert.False(prepared.IsTransientFailure);
    }

    [Fact]
    public async Task PrepareAsync_LeavesTransientMainFileFailureForLaterAttemptInsteadOfThumbnail()
    {
        var downloader = new ScriptedDownloader(
            ("video", MediaOperationResult<DownloadedMedia>.TransientFailure()),
            ("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.FileOrThumbnailOnPermanentFailure, TestContext.Current.CancellationToken);

        // Telegram сбоит ненадолго: описание по превью стало бы окончательным, лучше повторить
        // попытку с самим файлом - превью даже не качается
        Assert.True(prepared.IsFailed);
        Assert.True(prepared.IsTransientFailure);
        Assert.Equal("video", Assert.Single(downloader.Requested));
    }

    [Fact]
    public async Task PrepareAsync_TakesThumbnailWhenMainFileIsUnusableForGood()
    {
        var downloader = new ScriptedDownloader(
            ("video", MediaOperationResult<DownloadedMedia>.PermanentFailure()),
            ("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.FileOrThumbnailOnPermanentFailure, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.True(prepared.Value.IsThumbnailFallback);
    }

    [Fact]
    public async Task PrepareAsync_FileOrThumbnailTakesThumbnailEvenAfterTransientFailure()
    {
        // Ответ бота ждать следующей попытки не может: ему превью нужно сразу
        var downloader = new ScriptedDownloader(
            ("video", MediaOperationResult<DownloadedMedia>.TransientFailure()),
            ("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.True(prepared.Value.IsThumbnailFallback);
    }

    [Fact]
    public async Task PrepareAsync_ThumbnailOnlyDoesNotTouchMainFile()
    {
        var downloader = new ScriptedDownloader(("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(Video(fileSize: 1000), MediaPreparationSource.ThumbnailOnly, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.True(prepared.Value.IsThumbnailFallback);
        Assert.Equal("thumbnail", Assert.Single(downloader.Requested));
    }

    [Fact]
    public async Task PrepareAsync_TurnsAnimatedStickerIntoAviVideo()
    {
        var tgs = LottieSamples.Gzip(LottieSamples.Sticker());
        var downloader = new ScriptedDownloader(("sticker", Downloaded(tgs, MediaFormat.LottieSticker)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(AnimatedSticker(), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.Equal(PreparedMediaKind.VideoFile, prepared.Value.Kind);
        Assert.False(prepared.Value.IsThumbnailFallback);
        Assert.NotNull(prepared.Value.Animation);
        // "UklGR" - это "RIFF" в base64
        Assert.StartsWith("data:video/x-msvideo;base64,UklGR", prepared.Value.DataUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrepareAsync_FallsBackToThumbnailWhenStickerIsRejected()
    {
        var evil = LottieSamples.Gzip(LottieSamples.NestedGroups(30_000));
        var downloader = new ScriptedDownloader(
            ("sticker", Downloaded(evil, MediaFormat.LottieSticker)),
            ("thumbnail", Downloaded(Jpeg, MediaFormat.Jpeg)));
        var preparer = CreatePreparer(downloader);

        var prepared = await preparer.PrepareAsync(AnimatedSticker(), MediaPreparationSource.FileOrThumbnail, TestContext.Current.CancellationToken);

        Assert.False(prepared.IsFailed);
        Assert.True(prepared.Value.IsThumbnailFallback);
    }

    private static DbChatMessageMedia Video(long fileSize)
    {
        return new()
        {
            Kind = DbMediaKind.Video,
            FileUniqueId = "video",
            DownloadFileId = "video",
            ThumbnailFileId = "thumbnail",
            FileSize = fileSize,
            IsAnimated = true
        };
    }

    private static DbChatMessageMedia AnimatedSticker()
    {
        return new()
        {
            Kind = DbMediaKind.Sticker,
            FileUniqueId = "sticker",
            DownloadFileId = "sticker",
            ThumbnailFileId = "thumbnail",
            IsAnimated = true
        };
    }

    private static MediaOperationResult<DownloadedMedia> Downloaded(byte[] content, MediaFormat format)
    {
        return MediaOperationResult<DownloadedMedia>.Success(new(content, format));
    }

    private static DefaultMediaPreparer CreatePreparer(ITelegramMediaDownloader downloader)
    {
        var renderer = new DefaultAnimatedStickerRenderer(
            new DefaultAnimatedStickerRendererOptions(TimeSpan.FromSeconds(30)),
            TimeProvider.System,
            NullLogger<DefaultAnimatedStickerRenderer>.Instance);
        var capabilities = LlmCapabilitiesConfiguration.Convert(new LlmCapabilitiesOptions
        {
            Image = true,
            Video = true
        });
        return new(downloader, renderer, capabilities, NullLogger<DefaultMediaPreparer>.Instance);
    }

    private sealed class ScriptedDownloader(params (string FileId, MediaOperationResult<DownloadedMedia> Result)[] results) : ITelegramMediaDownloader
    {
        private readonly ConcurrentQueue<string> _requested = new();
        private readonly Dictionary<string, MediaOperationResult<DownloadedMedia>> _results = results.ToDictionary(static x => x.FileId, static x => x.Result);

        public string[] Requested => [.. _requested];

        public Task<MediaOperationResult<DownloadedMedia>> DownloadAsync(string fileId, CancellationToken cancellationToken)
        {
            _requested.Enqueue(fileId);
            return Task.FromResult(_results.TryGetValue(fileId, out var result)
                ? result
                : MediaOperationResult<DownloadedMedia>.PermanentFailure());
        }
    }
}

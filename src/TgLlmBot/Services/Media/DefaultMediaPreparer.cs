using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Models;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Готовит вложение к показу модели, выбирая способ по формату скачанного файла и по её
///     капабилитям.
/// </summary>
/// <remarks>
///     <para>
///         Модель одна на всё, и показать ей можно только то, что она видит: картинку при
///         включённом <see cref="LlmCapabilitiesConfiguration.Image" />, видео - при включённом
///         <see cref="LlmCapabilitiesConfiguration.Video" />. Чем вложение станет для модели,
///         известно ещё до скачивания, поэтому что капабилити не покрывают, не качается вовсе -
///         ни основной файл, ни статическое превью: показывать модели один кадр видео незачем,
///         если видео она смотреть не умеет.
///     </para>
///     <para>
///         Способов три. Картинка уходит как есть. Видео (WEBM видео-стикеров, MP4 гифок и видео)
///         уходит файлом целиком: декодировать его и нарезать кадры будет сервер модели, у которого
///         на это есть и OpenCV, и вычислительные ресурсы. Анимированный стикер (TGS) не откроет ни
///         один декодер видео, поэтому его кадры рисуются здесь, на месте, и собираются в MJPEG-AVI.
///         Если с основным файлом не сложилось, в дело идёт статическое превью от Telegram:
///         один кадр в истории всё равно лучше, чем "разглядеть не удалось". Фоновому описанию,
///         у которого есть следующие попытки, превью после временного сбоя не нужно
///         (<see cref="MediaPreparationSource.FileOrThumbnailOnPermanentFailure" />): описание
///         по одному кадру стало бы окончательным, а сам файл через пять минут, скорее всего, скачается.
///     </para>
///     <para>
///         Файл больше 20 МБ Bot API не отдаёт, поэтому такой по размеру из метаданных
///         (<see cref="DbChatMessageMedia.FileSize" />) не запрашивается вовсе - сразу берётся превью.
///     </para>
/// </remarks>
public partial class DefaultMediaPreparer : IMediaPreparer
{
    private readonly LlmCapabilitiesConfiguration _capabilities;
    private readonly ITelegramMediaDownloader _downloader;
    private readonly ILogger<DefaultMediaPreparer> _logger;
    private readonly IAnimatedStickerRenderer _renderer;

    public DefaultMediaPreparer(
        ITelegramMediaDownloader downloader,
        IAnimatedStickerRenderer renderer,
        LlmCapabilitiesConfiguration capabilities,
        ILogger<DefaultMediaPreparer> logger)
    {
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(logger);
        _downloader = downloader;
        _renderer = renderer;
        _capabilities = capabilities;
        _logger = logger;
    }

    public async Task<Result<PreparedMedia>> PrepareAsync(DbChatMessageMedia media, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(media, MediaPreparationSource.FileOrThumbnail, cancellationToken);
        return prepared.IsFailed
            ? Result<PreparedMedia>.Fail()
            : Result<PreparedMedia>.Success(prepared.Value);
    }

    public async Task<MediaOperationResult<PreparedMedia>> PrepareAsync(
        DbChatMessageMedia media,
        MediaPreparationSource source,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(media);

        // По виду вложения в чате понятно, чем оно станет для модели: если капабилити этого
        // не покрывают, ни основной файл, ни статическое превью качать незачем - модель
        // такое не смотрит, и показывать ей один кадр видео вместо движения незачем
        if (!_capabilities.Supports(media.Kind, media.IsAnimated))
        {
            Log.CapabilityNotCovered(_logger, media.FileUniqueId, media.Kind);
            return MediaOperationResult<PreparedMedia>.PermanentFailure();
        }

        var mainFileFailedTransiently = false;
        if (source is MediaPreparationSource.FileOrThumbnail or MediaPreparationSource.FileOrThumbnailOnPermanentFailure
            && !string.IsNullOrEmpty(media.DownloadFileId))
        {
            if (media.FileSize is { } fileSize && fileSize > TelegramFileLimits.MaxDownloadBytes)
            {
                // Bot API такой файл не отдаст: и getFile звать незачем, сразу берём превью
                Log.MainFileTooLarge(_logger, media.FileUniqueId, media.Kind, fileSize, TelegramFileLimits.MaxDownloadBytes);
            }
            else
            {
                var prepared = await PrepareFromFileAsync(media, media.DownloadFileId, cancellationToken);
                if (!prepared.IsFailed && _capabilities.Supports(prepared.Value.Kind))
                {
                    return prepared;
                }

                mainFileFailedTransiently = prepared.IsTransientFailure;
                if (mainFileFailedTransiently && source is MediaPreparationSource.FileOrThumbnailOnPermanentFailure)
                {
                    // Сеть, Telegram или занятый рендерер подвели ненадолго: сам файл стоит
                    // попробовать ещё раз, а описание по превью стало бы окончательным
                    Log.MainFileDeferred(_logger, media.FileUniqueId, media.Kind);
                    return MediaOperationResult<PreparedMedia>.TransientFailure();
                }

                // Не поехало: файл не скачался, формат не опознался или оказался тем, чего модель
                // не видит (по виду из чата не угадать, например, GIF внутри гифки) - остаётся превью
                Log.MainFileNotShowable(_logger, media.FileUniqueId, media.Kind);
            }
        }

        var thumbnail = await PrepareThumbnailAsync(media, cancellationToken);
        if (!thumbnail.IsFailed)
        {
            return thumbnail;
        }

        // Временный сбой хоть на одном из путей - повод попробовать позже ещё раз
        return MediaOperationResult<PreparedMedia>.Failure(mainFileFailedTransiently || thumbnail.IsTransientFailure);
    }

    private async Task<MediaOperationResult<PreparedMedia>> PrepareThumbnailAsync(DbChatMessageMedia media, CancellationToken cancellationToken)
    {
        var thumbnailFileId = media.ThumbnailFileId;
        if (string.IsNullOrEmpty(thumbnailFileId) || !_capabilities.Image)
        {
            return MediaOperationResult<PreparedMedia>.PermanentFailure();
        }

        var thumbnail = await _downloader.DownloadAsync(thumbnailFileId, cancellationToken);
        if (thumbnail.IsFailed)
        {
            return MediaOperationResult<PreparedMedia>.Failure(thumbnail.IsTransientFailure);
        }

        if (!MediaFormatDetector.IsImage(thumbnail.Value.Format))
        {
            return MediaOperationResult<PreparedMedia>.PermanentFailure();
        }

        Log.ThumbnailUsed(_logger, media.FileUniqueId, media.Kind);
        return MediaOperationResult<PreparedMedia>.Success(PreparedMedia.ThumbnailImage(
            thumbnail.Value.Content,
            thumbnail.Value.MediaType));
    }

    private async Task<MediaOperationResult<PreparedMedia>> PrepareFromFileAsync(
        DbChatMessageMedia media,
        string downloadFileId,
        CancellationToken cancellationToken)
    {
        var downloaded = await _downloader.DownloadAsync(downloadFileId, cancellationToken);
        if (downloaded.IsFailed)
        {
            return MediaOperationResult<PreparedMedia>.Failure(downloaded.IsTransientFailure);
        }

        var content = downloaded.Value.Content;
        var format = downloaded.Value.Format;
        if (format is MediaFormat.LottieSticker)
        {
            // Кадры, отрисованные у себя, уходят модели обычным видеофайлом
            var rendered = await _renderer.RenderAsync(content, cancellationToken);
            if (rendered.IsFailed)
            {
                return MediaOperationResult<PreparedMedia>.Failure(rendered.IsTransientFailure);
            }

            return MediaOperationResult<PreparedMedia>.Success(PreparedMedia.RenderedVideo(rendered.Value));
        }

        // Настоящий GIF среди движущихся вложений тоже отдаём как видео: media type в data-url
        // vLLM всё равно не смотрит, а OpenCV разложит гифку на кадры не хуже MP4.
        // Как картинку такое отправлять жалко: модель увидела бы только первый кадр.
        if (MediaFormatDetector.IsVideo(format) || (format is MediaFormat.Gif && media.IsAnimated))
        {
            return MediaOperationResult<PreparedMedia>.Success(PreparedMedia.VideoFile(content, downloaded.Value.MediaType));
        }

        if (MediaFormatDetector.IsImage(format))
        {
            return MediaOperationResult<PreparedMedia>.Success(PreparedMedia.Image(content, downloaded.Value.MediaType));
        }

        Log.FormatNotShowable(_logger, media.FileUniqueId, format);
        return MediaOperationResult<PreparedMedia>.PermanentFailure();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Model capabilities do not cover {Kind} {FileUniqueId}, thumbnail is not prepared")]
        public static partial void CapabilityNotCovered(ILogger logger, string fileUniqueId, DbMediaKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Falling back to the static thumbnail of {Kind} {FileUniqueId}")]
        public static partial void ThumbnailUsed(ILogger logger, string fileUniqueId, DbMediaKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Main file of {Kind} {FileUniqueId} gave nothing showable, trying its thumbnail")]
        public static partial void MainFileNotShowable(ILogger logger, string fileUniqueId, DbMediaKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Main file of {Kind} {FileUniqueId} failed transiently, it is left for a later attempt instead of the thumbnail")]
        public static partial void MainFileDeferred(ILogger logger, string fileUniqueId, DbMediaKind kind);

        [LoggerMessage(Level = LogLevel.Information, Message = "Main file of {Kind} {FileUniqueId} has {FileSize} bytes, more than Bot API serves ({MaxFileSize}), trying its thumbnail")]
        public static partial void MainFileTooLarge(ILogger logger, string fileUniqueId, DbMediaKind kind, long fileSize, int maxFileSize);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Nothing to show the model for file {FileUniqueId} of {Format}")]
        public static partial void FormatNotShowable(ILogger logger, string fileUniqueId, MediaFormat format);
    }
}

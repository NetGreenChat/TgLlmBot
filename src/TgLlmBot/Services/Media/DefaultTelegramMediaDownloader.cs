using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace TgLlmBot.Services.Media;

public partial class DefaultTelegramMediaDownloader : ITelegramMediaDownloader
{
    /// <summary>
    ///     Бюджет на скачивание одного файла - вместе с <c>getFile</c>.
    /// </summary>
    /// <remarks>
    ///     Таймаут HttpClient кончается на заголовках ответа, а тело Telegram.Bot читает уже без
    ///     него: пришли заголовки и встал поток - и скачивание висит, пока соединение не порвётся
    ///     само, а вместе с ним стоит воркер чата. Файл до 20 МБ из Bot API качается за секунды;
    ///     не уложился в минуту - сбой временный, следующая попытка может пройти.
    /// </remarks>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(60);

    private readonly TelegramBotClient _bot;
    private readonly ILogger<DefaultTelegramMediaDownloader> _logger;
    private readonly TimeProvider _timeProvider;

    public DefaultTelegramMediaDownloader(
        TelegramBotClient bot,
        TimeProvider timeProvider,
        ILogger<DefaultTelegramMediaDownloader> logger)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _bot = bot;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    [SuppressMessage("ReSharper", "ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract")]
    public async Task<MediaOperationResult<DownloadedMedia>> DownloadAsync(string fileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(fileId))
        {
            return MediaOperationResult<DownloadedMedia>.PermanentFailure();
        }

        using var timeout = new CancellationTokenSource(DownloadTimeout, _timeProvider);
        using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var file = await _bot.GetFile(fileId, download.Token);
            if (file is null || string.IsNullOrEmpty(file.FilePath))
            {
                Log.FileMetadataMissing(_logger, fileId);
                return MediaOperationResult<DownloadedMedia>.PermanentFailure();
            }

            // Размер проверяем по метаданным, до самой загрузки: тащить в память то,
            // что Bot API всё равно не отдаст целиком, незачем
            if (file.FileSize > TelegramFileLimits.MaxDownloadBytes)
            {
                Log.FileTooLarge(_logger, fileId, file.FileSize.Value, TelegramFileLimits.MaxDownloadBytes);
                return MediaOperationResult<DownloadedMedia>.PermanentFailure();
            }

            var content = await DownloadContentAsync(file.FilePath, file.FileSize, download.Token);
            if (content is null)
            {
                Log.UndeclaredFileTooLarge(_logger, fileId, TelegramFileLimits.MaxDownloadBytes);
                return MediaOperationResult<DownloadedMedia>.PermanentFailure();
            }

            var format = MediaFormatDetector.Detect(content);
            if (format is null)
            {
                Log.UnsupportedFormat(_logger, fileId, content.Length);
                return MediaOperationResult<DownloadedMedia>.PermanentFailure();
            }

            Log.FileDownloaded(_logger, fileId, content.Length, format.Value);
            return MediaOperationResult<DownloadedMedia>.Success(new(content, format.Value));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            // Отмену посреди скачивания Telegram.Bot заворачивает в RequestException - наверх
            // уходит именно отмена, иначе остановка приложения выглядела бы сбоем вложения
            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (Exception ex) when (timeout.IsCancellationRequested)
        {
            // Telegram не уложился в бюджет - встал посреди тела или вовсе не ответил
            Log.DownloadTimedOut(_logger, fileId, (long) DownloadTimeout.TotalSeconds, ex);
            return MediaOperationResult<DownloadedMedia>.TransientFailure();
        }
        catch (ApiRequestException ex)
        {
            // Ответ Bot API с кодом ошибки: 429 и 5xx пройдут, если подождать, а 400 ("file is
            // too big", "wrong file_id") не пройдёт никогда
            var isTransient = ex.ErrorCode is 429 or >= 500;
            Log.TelegramRejectedFile(_logger, fileId, ex.ErrorCode, ex.Message, isTransient);
            return MediaOperationResult<DownloadedMedia>.Failure(isTransient);
        }
        catch (RequestException ex) when (ex.InnerException is NotSupportedException)
        {
            // Буфер под объявленный в getFile размер не растёт: Telegram прислал больше, чем обещал
            Log.FileLongerThanDeclared(_logger, fileId, ex);
            return MediaOperationResult<DownloadedMedia>.PermanentFailure();
        }
        catch (RequestException ex)
        {
            // Сеть, таймаут или ответ не от Bot API: без кода ответа или с 408/429/5xx - временно.
            // Обрыв посреди тела файла Telegram.Bot заворачивает в RequestException с кодом уже
            // полученного ответа - 200: это тоже сеть, а не отказ отдавать файл
            var isTransient = ex.HttpStatusCode is not { } status
                              || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                              || (int) status >= 500
                              || ((int) status is >= 200 and < 300 && IsInterruptedTransfer(ex.InnerException));
            Log.DownloadRequestFailed(_logger, fileId, isTransient, ex);
            return MediaOperationResult<DownloadedMedia>.Failure(isTransient);
        }
        catch (Exception ex)
        {
            // Непонятно, что случилось, - судьбу вложения решит лимит попыток
            Log.DownloadFailed(_logger, fileId, ex);
            return MediaOperationResult<DownloadedMedia>.TransientFailure();
        }
    }

    /// <summary>
    ///     Оборвалась ли передача по вине сети: соединение сброшено или закрыто посреди тела,
    ///     сокет отвалился, чтение не дождалось данных.
    /// </summary>
    private static bool IsInterruptedTransfer(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            // HttpIOException ("response ended prematurely") - тоже IOException
            if (current is IOException or SocketException or HttpRequestException or TimeoutException or OperationCanceledException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Качает файл в память.
    /// </summary>
    /// <returns>Содержимое файла либо <see langword="null" />, если файл оказался больше, чем отдаёт Bot API.</returns>
    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    private async Task<byte[]?> DownloadContentAsync(string filePath, long? declaredSize, CancellationToken cancellationToken)
    {
        if (declaredSize is > 0)
        {
            // Размер известен заранее: файл качается прямо в массив нужной длины - без перевыделений
            // по мере роста буфера и без копии в конце. Массив не растёт: пришли Telegram больше
            // обещанного, запись упадёт, а не раздует память
            var buffer = new byte[declaredSize.Value];
            using (var destination = new MemoryStream(buffer, true))
            {
                await _bot.DownloadFile(filePath, destination, cancellationToken);
                return destination.Position == buffer.Length
                    ? buffer
                    : buffer.AsSpan(0, (int) destination.Position).ToArray();
            }
        }

        // Telegram размер не сообщил - такого почти не бывает, качаем в растущий буфер
        using (var destination = new MemoryStream())
        {
            await _bot.DownloadFile(filePath, destination, cancellationToken);
            if (destination.Length > TelegramFileLimits.MaxDownloadBytes)
            {
                return null;
            }

            return destination.ToArray();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Downloaded Telegram file {FileId}: {ContentLength} bytes of {Format}")]
        public static partial void FileDownloaded(ILogger logger, string fileId, int contentLength, MediaFormat format);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram returned no downloadable path for file {FileId}")]
        public static partial void FileMetadataMissing(ILogger logger, string fileId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram file {FileId} of {FileSize} bytes exceeds the limit of {MaxFileSize} bytes")]
        public static partial void FileTooLarge(ILogger logger, string fileId, long fileSize, int maxFileSize);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram file {FileId} without a declared size turned out larger than {MaxFileSize} bytes")]
        public static partial void UndeclaredFileTooLarge(ILogger logger, string fileId, int maxFileSize);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram file {FileId} of {ContentLength} bytes is of a format the vision model cannot open")]
        public static partial void UnsupportedFormat(ILogger logger, string fileId, int contentLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram refused to serve file {FileId} with error {ErrorCode} ({Description}), transient: {IsTransient}")]
        public static partial void TelegramRejectedFile(ILogger logger, string fileId, int errorCode, string description, bool isTransient);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram file {FileId} turned out longer than its declared size")]
        public static partial void FileLongerThanDeclared(ILogger logger, string fileId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram file {FileId} was not downloaded within {TimeoutSeconds} s")]
        public static partial void DownloadTimedOut(ILogger logger, string fileId, long timeoutSeconds, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to download Telegram file {FileId}, transient: {IsTransient}")]
        public static partial void DownloadRequestFailed(ILogger logger, string fileId, bool isTransient, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to download Telegram file {FileId}")]
        public static partial void DownloadFailed(ILogger logger, string fileId, Exception exception);
    }
}

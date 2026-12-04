using System.Threading;
using System.Threading.Tasks;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Скачивает файлы вложений из Telegram и отдаёт только то, формат чего удалось опознать.
/// </summary>
public interface ITelegramMediaDownloader
{
    /// <summary>
    ///     Скачивает файл по его идентификатору.
    /// </summary>
    /// <param name="fileId">Идентификатор файла в Telegram.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    ///     Содержимое файла с определённым по сигнатуре форматом либо неудача: временная - если
    ///     подвела сеть или Telegram (таймаут, 429, 5xx), постоянная - если файл пустой, слишком
    ///     большой, неизвестного формата или Telegram отказался его отдавать.
    /// </returns>
    Task<MediaOperationResult<DownloadedMedia>> DownloadAsync(string fileId, CancellationToken cancellationToken);
}

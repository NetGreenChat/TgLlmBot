using System.Threading;
using System.Threading.Tasks;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Разворачивает анимированный стикер Telegram (TGS) в цепочку кадров.
/// </summary>
/// <remarks>
///     TGS - это gzip-нутый Lottie-JSON, то есть векторная анимация: ни один декодер видео её
///     не откроет, поэтому кадры приходится рисовать у себя. Видео-стикеры (WEBM) через этот
///     рендерер не идут - их файл целиком понимает сервер модели.
/// </remarks>
public interface IAnimatedStickerRenderer
{
    /// <summary>
    ///     Рисует из анимации несколько равномерно распределённых по времени кадров.
    /// </summary>
    /// <param name="content">Содержимое файла TGS.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    ///     Кадры в JPEG вместе с таймингом исходника либо неудача: постоянная - если это не Lottie,
    ///     анимация не прошла проверку, не разобралась, не нарисовала ничего видимого, не
    ///     отрисовалась или не уложилась в бюджет времени или памяти; временная - если все слоты
    ///     отрисовки заняты.
    /// </returns>
    Task<MediaOperationResult<RenderedAnimation>> RenderAsync(byte[] content, CancellationToken cancellationToken);
}

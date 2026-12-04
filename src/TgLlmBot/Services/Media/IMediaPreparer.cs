using System.Threading;
using System.Threading.Tasks;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Models;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Превращает вложение сообщения в то, что модель сможет открыть: качает файл, опознаёт
///     формат и, если нужно, разворачивает анимацию в видео. Учитывает капабилити модели:
///     чего она не видит, то и готовить незачем.
/// </summary>
public interface IMediaPreparer
{
    /// <summary>
    ///     Готовит вложение к показу модели: сам файл, а если с ним не сложилось - превью.
    /// </summary>
    /// <param name="media">Метаданные вложения из истории чата.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    ///     Подготовленное вложение либо признак неудачи - если показать модели нечего:
    ///     файл не скачался, формат не опознан, капабилити модели такого не покрывают,
    ///     а статического превью нет или оно тоже не далось.
    /// </returns>
    Task<Result<PreparedMedia>> PrepareAsync(DbChatMessageMedia media, CancellationToken cancellationToken);

    /// <summary>
    ///     Готовит вложение к показу модели из указанного источника и сообщает, стоит ли
    ///     повторить попытку позже, если не вышло.
    /// </summary>
    /// <param name="media">Метаданные вложения из истории чата.</param>
    /// <param name="source">Что показывать: сам файл с подстраховкой превью или только превью.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    ///     Подготовленное вложение либо неудача. Неудача временная, если хоть на одном из путей
    ///     (сам файл или превью) подвела сеть, Telegram или занятый рендерер: позже может пройти.
    /// </returns>
    Task<MediaOperationResult<PreparedMedia>> PrepareAsync(
        DbChatMessageMedia media,
        MediaPreparationSource source,
        CancellationToken cancellationToken);
}

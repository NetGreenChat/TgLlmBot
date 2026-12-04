using System.Threading;
using System.Threading.Tasks;
using TgLlmBot.Models;

namespace TgLlmBot.Services.DataAccess.MediaDescriptions;

/// <summary>
///     Кэш описаний вложений по чату и стабильному идентификатору файла в Telegram.
/// </summary>
/// <remarks>
///     Мемы и стикеры прилетают в чат одни и те же по многу раз. Прогонять их через модель
///     каждый раз - минуты ожидания на ровном месте, поэтому описание переиспользуется.
///     У каждого чата кэш свой: описание снимается с оглядкой на историю чата, и её подробности
///     не должны всплывать в других чатах.
/// </remarks>
public interface IMediaDescriptionCache
{
    /// <summary>
    ///     Возвращает ранее полученное описание файла, если оно есть.
    /// </summary>
    Task<Result<CachedMediaDescription>> TryGetAsync(long chatId, string fileUniqueId, CancellationToken cancellationToken);

    /// <summary>
    ///     Запоминает описание файла.
    /// </summary>
    /// <param name="chatId">Чат, в истории которого снято описание.</param>
    /// <param name="fileUniqueId">Стабильный идентификатор файла в Telegram.</param>
    /// <param name="description">Описание вложения.</param>
    /// <param name="isFallback">
    ///     Описание снято со статического превью, а не с самого файла.
    /// </param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <remarks>
    ///     Повторная запись ничего не меняет - кроме одного случая: описание, снятое с самого файла,
    ///     вытесняет то, что раньше сняли с превью. Иначе один сбой рендеринга навсегда оставил бы
    ///     анимированный стикер одним кадром.
    /// </remarks>
    Task StoreAsync(long chatId, string fileUniqueId, string description, bool isFallback, CancellationToken cancellationToken);
}

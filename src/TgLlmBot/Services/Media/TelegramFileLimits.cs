namespace TgLlmBot.Services.Media;

/// <summary>
///     Ограничения Bot API на файлы вложений.
/// </summary>
public static class TelegramFileLimits
{
    /// <summary>
    ///     Больше 20 МБ Bot API боту не отдаёт: на <c>getFile</c> такого файла приходит 400
    ///     "file is too big". Вложение крупнее показывается модели своим превью.
    /// </summary>
    public const int MaxDownloadBytes = 20 * 1024 * 1024;
}

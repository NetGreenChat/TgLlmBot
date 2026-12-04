namespace TgLlmBot.Services.Media;

/// <summary>
///     Что из файлов вложения показывать модели.
/// </summary>
public enum MediaPreparationSource
{
    /// <summary>
    ///     Сам файл вложения, а если с ним не сложилось - статическое превью от Telegram.
    /// </summary>
    FileOrThumbnail = 1,

    /// <summary>
    ///     Только статическое превью: сам файл уже показывали модели, и сервер модели от него
    ///     отказался (не декодировал, не принял по размеру) - повтор дал бы тот же отказ.
    /// </summary>
    ThumbnailOnly = 2
}

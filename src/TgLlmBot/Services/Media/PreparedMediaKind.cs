namespace TgLlmBot.Services.Media;

/// <summary>
///     Чем подготовленное вложение является для модели.
/// </summary>
public enum PreparedMediaKind
{
    /// <summary>
    ///     Одна статическая картинка.
    /// </summary>
    Image = 1,

    /// <summary>
    ///     Файл видео целиком: на кадры его разложит уже сервер модели. Сюда же относится видео,
    ///     собранное из кадров анимированного стикера (<see cref="PreparedMedia.RenderedVideo" />).
    /// </summary>
    VideoFile = 2
}

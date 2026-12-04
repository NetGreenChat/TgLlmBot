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
    VideoFile = 2,

    /// <summary>
    ///     Цепочка кадров через запятую в одном data-url. Больше не создаётся: rust-фронтенд vLLM
    ///     такой data-url не принимает, и кадры анимации уходят модели видеофайлом
    ///     (<see cref="VideoFile" />). Значение будет удалено, когда на него не останется ссылок.
    /// </summary>
    RenderedFrames = 3
}

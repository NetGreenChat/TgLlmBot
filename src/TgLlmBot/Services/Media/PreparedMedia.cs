using System;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Вложение, готовое к показу модели: собранный data-url и то, чем этот data-url
///     для модели является.
/// </summary>
/// <remarks>
///     Анимированный стикер (TGS) уходит модели так же, как любое другое видео, - одним файлом:
///     кадры, отрисованные у себя, собираются в MJPEG-AVI (<see cref="MjpegAviWriter" />).
///     Кадры через запятую в одном data-url и <c>media_io_kwargs</c> с их таймингом понимает
///     только Python-vLLM, а rust-фронтенд отвечает на них 400.
/// </remarks>
public sealed class PreparedMedia
{
    /// <summary>
    ///     Оговорка для модели о фоне видео, собранного из кадров анимированного стикера
    ///     (<see cref="Animation" /> не <see langword="null" />): без неё модель описывает серую
    ///     подложку как часть рисунка.
    /// </summary>
    /// <remarks>
    ///     Фон у стикера прозрачный, а кадры рисуются на ровном сером
    ///     (<see cref="LottieFrameRenderer.BackgroundColor" />), чтобы были видны и белые, и тёмные
    ///     детали. Формулировка выбрана по ответам настоящей модели: с ней она реже упоминает серый
    ///     фон и чаще называет фон стикера прозрачным.
    /// </remarks>
    public const string RenderedAnimationBackgroundNote =
        "Прозрачный фон стикера при отрисовке заменён ровным серым, чтобы были видны и белые, и тёмные детали. "
        + "Серый фон частью стикера не является - не упоминай его.";

    private const string DataUrlPrefix = "data:";

    private const string Base64Marker = ";base64,";

    private PreparedMedia(
        PreparedMediaKind kind,
        string dataUrl,
        int payloadBytes,
        RenderedAnimation? animation,
        bool isThumbnailFallback)
    {
        Kind = kind;
        DataUrl = dataUrl;
        PayloadBytes = payloadBytes;
        Animation = animation;
        IsThumbnailFallback = isThumbnailFallback;
    }

    /// <summary>
    ///     Чем вложение является для модели.
    /// </summary>
    public PreparedMediaKind Kind { get; }

    /// <summary>
    ///     Готовый data-url, который уедет в запрос.
    /// </summary>
    public string DataUrl { get; }

    /// <summary>
    ///     Размер полезной нагрузки до base64 - для логов.
    /// </summary>
    public int PayloadBytes { get; }

    /// <summary>
    ///     Кадры и тайминг исходной анимации, если видео собрано из кадров, отрисованных у себя
    ///     (анимированный стикер TGS), иначе <see langword="null" />.
    /// </summary>
    /// <remarks>
    ///     Сам тайминг уже зашит в видео (частота кадров - кадры на длительность анимации), а здесь
    ///     нужен затем, чтобы промпт мог сказать модели, откуда у видео серый фон
    ///     (<see cref="RenderedAnimationBackgroundNote" />).
    /// </remarks>
    public RenderedAnimation? Animation { get; }

    /// <summary>
    ///     Модели показывается статическое превью от Telegram, а не само вложение: с основным
    ///     файлом не сложилось.
    /// </summary>
    /// <remarks>
    ///     Такое описание заведомо хуже того, что вышло бы из самого файла, - по нему не судят
    ///     о движении и его не стоит запоминать в кэше как окончательное.
    /// </remarks>
    public bool IsThumbnailFallback { get; }

    /// <summary>
    ///     Статическая картинка: показывается модели как есть.
    /// </summary>
    public static PreparedMedia Image(byte[] content, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);
        return new(
            PreparedMediaKind.Image,
            BuildDataUrl(mediaType, content),
            content.Length,
            animation: null,
            isThumbnailFallback: false);
    }

    /// <summary>
    ///     Статическое превью от Telegram вместо самого вложения.
    /// </summary>
    public static PreparedMedia ThumbnailImage(byte[] content, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);
        return new(
            PreparedMediaKind.Image,
            BuildDataUrl(mediaType, content),
            content.Length,
            animation: null,
            isThumbnailFallback: true);
    }

    /// <summary>
    ///     Файл видео целиком: декодировать и нарезать кадры будет сервер модели.
    /// </summary>
    public static PreparedMedia VideoFile(byte[] content, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);
        return new(
            PreparedMediaKind.VideoFile,
            BuildDataUrl(mediaType, content),
            content.Length,
            animation: null,
            isThumbnailFallback: false);
    }

    /// <summary>
    ///     Видео, собранное из кадров анимации, отрисованных у себя: MJPEG-AVI с частотой
    ///     "кадры на длительность исходной анимации". Для модели это обычный файл видео.
    /// </summary>
    public static PreparedMedia RenderedVideo(RenderedAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        var video = MjpegAviWriter.Write(
            animation.Frames,
            animation.FrameWidth,
            animation.FrameHeight,
            animation.SourceDuration);
        return new(
            PreparedMediaKind.VideoFile,
            BuildDataUrl(MjpegAviWriter.MediaType, video),
            video.Length,
            animation,
            isThumbnailFallback: false);
    }

    /// <summary>
    ///     Собирает data-url одной аллокацией: base64 пишется сразу в итоговую строку, без
    ///     промежуточной строки и её копии при склейке.
    /// </summary>
    private static string BuildDataUrl(string mediaType, byte[] content)
    {
        var base64Length = checked(((content.Length + 2) / 3) * 4);
        var length = checked(DataUrlPrefix.Length + mediaType.Length + Base64Marker.Length + base64Length);
        return string.Create(length, (MediaType: mediaType, Content: content), static (destination, state) =>
        {
            DataUrlPrefix.CopyTo(destination);
            var position = DataUrlPrefix.Length;
            state.MediaType.CopyTo(destination[position..]);
            position += state.MediaType.Length;
            Base64Marker.CopyTo(destination[position..]);
            position += Base64Marker.Length;
            if (!Convert.TryToBase64Chars(state.Content, destination[position..], out var written) || written != destination.Length - position)
            {
                throw new InvalidOperationException("Base64 payload does not fit into the data URL.");
            }
        });
    }
}

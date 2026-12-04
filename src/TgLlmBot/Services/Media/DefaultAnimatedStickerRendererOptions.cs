using System;

namespace TgLlmBot.Services.Media;

public class DefaultAnimatedStickerRendererOptions
{
    /// <summary>
    ///     Потолок памяти дочернего процесса отрисовки по умолчанию.
    /// </summary>
    /// <remarks>
    ///     Дочерний процесс вместе с рантаймом .NET рисует любую из 124 настоящих анимаций Telegram
    ///     не больше чем в 60 МБ: запас тут многократный, а Raspberry Pi переживёт и две
    ///     одновременные отрисовки по 512 МБ. Вредная анимация доходит до потолка меньше чем за
    ///     секунду и убивается, не успев потеснить бота.
    /// </remarks>
    public const long DefaultMemoryLimitBytes = 512L * 1024 * 1024;

    public DefaultAnimatedStickerRendererOptions(TimeSpan renderTimeout)
        : this(renderTimeout, DefaultMemoryLimitBytes)
    {
    }

    public DefaultAnimatedStickerRendererOptions(TimeSpan renderTimeout, long memoryLimitBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(renderTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(memoryLimitBytes);
        RenderTimeout = renderTimeout;
        MemoryLimitBytes = memoryLimitBytes;
    }

    /// <summary>
    ///     Бюджет времени на отрисовку одного стикера - вместе с ожиданием свободного слота
    ///     отрисовки и запуском дочернего процесса. Что не уложилось, считается неотрисовываемым:
    ///     дочерний процесс убивается, а вложение уйдёт в модель превью.
    /// </summary>
    public TimeSpan RenderTimeout { get; }

    /// <summary>
    ///     Потолок памяти (рабочего набора) дочернего процесса отрисовки: вышедший за него процесс
    ///     убивается, а вложение уйдёт в модель превью.
    /// </summary>
    public long MemoryLimitBytes { get; }
}

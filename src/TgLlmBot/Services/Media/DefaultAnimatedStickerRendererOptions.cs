using System;

namespace TgLlmBot.Services.Media;

public class DefaultAnimatedStickerRendererOptions
{
    public DefaultAnimatedStickerRendererOptions(TimeSpan renderTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(renderTimeout, TimeSpan.Zero);
        RenderTimeout = renderTimeout;
    }

    /// <summary>
    ///     Бюджет времени на отрисовку одного стикера - вместе с ожиданием свободного слота
    ///     отрисовки. Что не уложилось, считается неотрисовываемым: вложение уйдёт в модель превью.
    /// </summary>
    public TimeSpan RenderTimeout { get; }
}

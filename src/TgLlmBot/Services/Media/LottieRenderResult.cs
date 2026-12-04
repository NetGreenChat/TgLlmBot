using System;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Исход отрисовки Lottie-анимации: кадры либо причина, по которой их нет.
/// </summary>
public sealed class LottieRenderResult
{
    private LottieRenderResult(LottieRenderStatus status, RenderedAnimation? animation)
    {
        Status = status;
        Animation = animation;
    }

    /// <summary>
    ///     Skottie не разобрал анимацию.
    /// </summary>
    public static LottieRenderResult NotParsed { get; } = new(LottieRenderStatus.NotParsed, null);

    /// <summary>
    ///     Анимация не нарисовала ничего видимого ни на одном кадре.
    /// </summary>
    public static LottieRenderResult Blank { get; } = new(LottieRenderStatus.Blank, null);

    public LottieRenderStatus Status { get; }

    /// <summary>
    ///     Кадры с таймингом исходника, если <see cref="Status" /> - <see cref="LottieRenderStatus.Rendered" />.
    /// </summary>
    public RenderedAnimation? Animation { get; }

    public static LottieRenderResult Rendered(RenderedAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        return new(LottieRenderStatus.Rendered, animation);
    }
}

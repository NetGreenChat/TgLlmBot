namespace TgLlmBot.Services.Media;

/// <summary>
///     Чем закончилась отрисовка Lottie-анимации.
/// </summary>
public enum LottieRenderStatus
{
    /// <summary>
    ///     Кадры нарисованы.
    /// </summary>
    Rendered = 0,

    /// <summary>
    ///     Skottie не разобрал анимацию: это не Lottie или битая анимация.
    /// </summary>
    NotParsed = 1,

    /// <summary>
    ///     Анимация не нарисовала ничего видимого ни на одном из кадров.
    /// </summary>
    Blank = 2
}

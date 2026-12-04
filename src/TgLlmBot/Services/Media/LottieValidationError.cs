namespace TgLlmBot.Services.Media;

/// <summary>
///     Почему Lottie-анимацию нельзя отдавать Skottie.
/// </summary>
public enum LottieValidationError
{
    /// <summary>
    ///     Анимация прошла проверку.
    /// </summary>
    None = 0,

    /// <summary>
    ///     Это не JSON-объект: битый JSON, комментарии, мусор после корня.
    /// </summary>
    MalformedJson = 1,

    /// <summary>
    ///     Вложенность глубже <see cref="LottieAnimationValidator.MaxDepth" />: так выглядят цепочки
    ///     вложенных групп, на которых Skottie переполняет нативный стек.
    /// </summary>
    TooDeep = 2,

    /// <summary>
    ///     В анимации есть повторитель (<c>"ty":"rp"</c>). Требования Telegram к TGS повторители
    ///     запрещают, а вложенные повторители размножают фигуры в геометрической прогрессии.
    /// </summary>
    Repeater = 3,

    /// <summary>
    ///     Слоёв больше <see cref="LottieAnimationValidator.MaxLayers" />.
    /// </summary>
    TooManyLayers = 4,

    /// <summary>
    ///     Фигур и масок больше <see cref="LottieAnimationValidator.MaxShapes" />.
    /// </summary>
    TooManyShapes = 5,

    /// <summary>
    ///     Ассетов больше <see cref="LottieAnimationValidator.MaxAssets" />.
    /// </summary>
    TooManyAssets = 6,

    /// <summary>
    ///     Прекомпозиции ссылаются друг на друга по кругу.
    /// </summary>
    PrecompositionCycle = 7,

    /// <summary>
    ///     Прекомпозиции, развёрнутые по всем ссылкам на них, дают слоёв или фигур больше
    ///     <see cref="LottieAnimationValidator.MaxExpandedLayers" /> или
    ///     <see cref="LottieAnimationValidator.MaxExpandedShapes" />: Skottie строит копию
    ///     прекомпозиции на каждую ссылку, и цепочка ссылок разрастается так же, как повторители.
    /// </summary>
    TooManyInstances = 8
}

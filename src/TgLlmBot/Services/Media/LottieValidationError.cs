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
    TooManyInstances = 8,

    /// <summary>
    ///     Эффект слоя (<c>ef</c>), кроме выражения-контрола «ADBE Layer Control» - единственного,
    ///     что встречается в настоящих анимациях. Требования Telegram к TGS эффекты слоёв
    ///     запрещают, а Skottie рисует их по-настоящему: десятки размытий на одном слое - это
    ///     гигабайты памяти, а эффект «SkSL Shader» выполняет код из самой анимации на каждом пикселе.
    /// </summary>
    LayerEffect = 9,

    /// <summary>
    ///     Стиль слоя (<c>sy</c>) - тень или свечение: то же размытие, что и у эффектов.
    /// </summary>
    LayerStyle = 10,

    /// <summary>
    ///     Смещение контура (<c>"ty":"op"</c>): Skottie считает его булевыми операциями над путями,
    ///     и на пути в несколько тысяч вершин это минуты процессора.
    /// </summary>
    OffsetPath = 11,

    /// <summary>
    ///     Склейка путей (<c>"ty":"mm"</c>) в режимах 2–5 обрабатывает вершин больше
    ///     <see cref="LottieAnimationValidator.MaxMergedPathVertices" /> за раз или больше
    ///     <see cref="LottieAnimationValidator.MaxExpandedMergedPathVertices" /> по всей анимации.
    ///     Требования Telegram к TGS склейку путей запрещают.
    /// </summary>
    MergePathsTooComplex = 12,

    /// <summary>
    ///     Вершин геометрии больше <see cref="LottieAnimationValidator.MaxExpandedPathVertices" />.
    /// </summary>
    TooManyVertices = 13,

    /// <summary>
    ///     Заливки и обводки рисуют вершин больше
    ///     <see cref="LottieAnimationValidator.MaxExpandedPaintedVertices" />: каждая из них заново
    ///     рисует всю геометрию своей группы, и тысяча заливок одного пути - это тысяча путей.
    /// </summary>
    TooManyPaintedVertices = 14,

    /// <summary>
    ///     Обводок пунктиром больше <see cref="LottieAnimationValidator.MaxExpandedDashedStrokes" />.
    /// </summary>
    TooManyDashedStrokes = 15,

    /// <summary>
    ///     Растушёвка маски (<c>f</c>) - размытие на каждую маску.
    /// </summary>
    MaskFeather = 16
}

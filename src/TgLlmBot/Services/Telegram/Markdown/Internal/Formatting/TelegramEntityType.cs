namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Вид форматирования, которое умеет передавать Telegram MarkdownV2.
/// </summary>
internal enum TelegramEntityType
{
    /// <summary>
    ///     Жирный: <c>*текст*</c>.
    /// </summary>
    Bold,

    /// <summary>
    ///     Курсив: <c>_текст_</c>.
    /// </summary>
    Italic,

    /// <summary>
    ///     Подчёркивание: <c>__текст__</c>.
    /// </summary>
    Underline,

    /// <summary>
    ///     Зачёркивание: <c>~текст~</c>.
    /// </summary>
    Strikethrough,

    /// <summary>
    ///     Спойлер: <c>||текст||</c>.
    /// </summary>
    Spoiler,

    /// <summary>
    ///     Код в строке: <c>`код`</c>.
    /// </summary>
    Code,

    /// <summary>
    ///     Блок кода: <c>```язык</c> ... <c>```</c>. Аргумент - язык (может отсутствовать).
    /// </summary>
    Pre,

    /// <summary>
    ///     Ссылка с текстом: <c>[текст](url)</c>. Аргумент - URL.
    /// </summary>
    TextLink,

    /// <summary>
    ///     Цитата: каждая её строка начинается с <c>&gt;</c>.
    /// </summary>
    Blockquote
}

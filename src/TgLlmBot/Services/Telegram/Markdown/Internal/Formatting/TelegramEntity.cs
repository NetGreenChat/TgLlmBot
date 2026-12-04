namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Сущность форматирования поверх видимого текста сообщения.
/// </summary>
/// <param name="Type">Вид форматирования.</param>
/// <param name="Start">Позиция начала в видимом тексте (UTF-16, включительно).</param>
/// <param name="End">Позиция конца в видимом тексте (UTF-16, не включительно).</param>
/// <param name="Argument">URL ссылки или язык блока кода, для остальных сущностей - <see langword="null" />.</param>
internal readonly record struct TelegramEntity(TelegramEntityType Type, int Start, int End, string? Argument);

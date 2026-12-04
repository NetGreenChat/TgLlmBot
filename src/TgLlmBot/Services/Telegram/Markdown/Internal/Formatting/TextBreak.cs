namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Место, где видимый текст удобно разрезать на отдельные сообщения: граница блока Markdown.
/// </summary>
/// <param name="Position">Позиция в видимом тексте, с которой начинается следующий блок.</param>
/// <param name="Priority">
///     Насколько хорошо резать именно здесь: 0 - между блоками верхнего уровня, дальше - глубже по вложенности
///     (пункты списка, абзацы внутри цитаты и т.д.). Меньше - лучше.
/// </param>
internal readonly record struct TextBreak(int Position, int Priority);

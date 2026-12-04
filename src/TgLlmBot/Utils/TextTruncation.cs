using System;

namespace TgLlmBot.Utils;

/// <summary>
///     Обрезка текста по длине без порчи UTF-16.
/// </summary>
public static class TextTruncation
{
    private const string Ellipsis = "…";

    /// <summary>
    ///     Обрезает строку до <paramref name="maxLength" /> символов UTF-16 (многоточие входит в лимит)
    ///     и никогда не оставляет на конце половину суррогатной пары: одиночную половину не примет
    ///     ни Npgsql (строгая кодировка), ни часть клиентов Telegram.
    /// </summary>
    public static string Truncate(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, Ellipsis.Length + 1);
        if (text.Length <= maxLength)
        {
            return text;
        }

        var cut = maxLength - Ellipsis.Length;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return string.Concat(text.AsSpan(0, cut), Ellipsis);
    }
}

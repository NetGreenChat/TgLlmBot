using System;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Html;

/// <summary>
///     Разбор HTML-конструкций, которые встречаются в ответах LLM: тегов, комментариев, объявлений.
/// </summary>
/// <remarks>
///     Работает за линейное время: тег ищется не дальше <see cref="MaxTagLength" /> символов, поэтому сотни незакрытых
///     <c>&lt;</c> и кавычек не дают квадратичного перебора (регулярных выражений здесь нет вовсе).
/// </remarks>
internal static class HtmlTagParser
{
    /// <summary>
    ///     Самый длинный тег, который ещё считается тегом. Всё длиннее - просто текст.
    /// </summary>
    private const int MaxTagLength = 2048;

    /// <summary>
    ///     Пытается разобрать HTML-конструкцию, которая начинается с <c>&lt;</c> в позиции <paramref name="start" />.
    /// </summary>
    /// <param name="html">Текст.</param>
    /// <param name="start">Позиция символа <c>&lt;</c>.</param>
    /// <param name="tag">Тег или <see langword="null" />, если это комментарий, объявление или инструкция обработки.</param>
    /// <param name="end">Позиция сразу после конструкции.</param>
    /// <returns><see langword="false" />, если в позиции не HTML, а обычный символ <c>&lt;</c>.</returns>
    public static bool TryParse(string html, int start, out HtmlTag? tag, out int end)
    {
        ArgumentNullException.ThrowIfNull(html);
        tag = null;
        end = start;
        if (start >= html.Length - 1 || html[start] != '<')
        {
            return false;
        }

        var rest = html.AsSpan(start);
        if (rest.StartsWith("<!--", StringComparison.Ordinal))
        {
            var close = rest[4..].IndexOf("-->", StringComparison.Ordinal);
            end = close < 0 ? html.Length : start + 4 + close + 3;
            return true;
        }

        if (rest.StartsWith("<![CDATA[", StringComparison.Ordinal))
        {
            var close = rest.IndexOf("]]>", StringComparison.Ordinal);
            end = close < 0 ? html.Length : start + close + 3;
            return true;
        }

        if (rest[1] == '?' || (rest[1] == '!' && rest.Length > 2 && char.IsAsciiLetter(rest[2])))
        {
            // <?инструкция?> или <!DOCTYPE ...>
            var close = FindTagEnd(html, start + 2);
            if (close < 0)
            {
                return false;
            }

            end = close + 1;
            return true;
        }

        var position = start + 1;
        var isClosing = html[position] == '/';
        if (isClosing)
        {
            position++;
        }

        var nameStart = position;
        var nameLength = GetNameLength(html.AsSpan(nameStart));
        if (nameLength == 0)
        {
            return false;
        }

        position += nameLength;
        var tagEnd = FindTagEnd(html, position);
        if (tagEnd < 0)
        {
            return false;
        }

        var name = html[nameStart..position].ToLowerInvariant();
        var attributes = html[position..tagEnd];
        var isSelfClosing = attributes.TrimEnd().EndsWith('/', StringComparison.Ordinal);
        tag = new(name, isClosing, isSelfClosing, attributes);
        end = tagEnd + 1;
        return true;
    }

    /// <summary>
    ///     Имя открывающего или закрывающего тега, которым начинается <paramref name="text" />, в нижнем регистре,
    ///     или <see langword="null" />, если там не тег (комментарий, объявление или просто символ <c>&lt;</c>).
    ///     Где тег заканчивается, не проверяется.
    /// </summary>
    public static string? ReadTagName(ReadOnlySpan<char> text)
    {
        if (text.Length < 2 || text[0] != '<')
        {
            return null;
        }

        var nameStart = text[1] == '/' ? 2 : 1;
        var nameLength = GetNameLength(text[nameStart..]);
        return nameLength == 0 ? null : text.Slice(nameStart, nameLength).ToString().ToLowerInvariant();
    }

    /// <summary>
    ///     Длина имени тега в начале <paramref name="text" /> (буква, дальше буквы, цифры и дефисы) или 0, если имени нет
    ///     или сразу за ним стоит что-то кроме пробельного символа, <c>&gt;</c> и <c>/</c>.
    /// </summary>
    private static int GetNameLength(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !char.IsAsciiLetter(text[0]))
        {
            return 0;
        }

        var length = 1;
        while (length < text.Length && (char.IsAsciiLetterOrDigit(text[length]) || text[length] == '-'))
        {
            length++;
        }

        if (length < text.Length && !char.IsWhiteSpace(text[length]) && text[length] is not ('>' or '/'))
        {
            return 0;
        }

        return length;
    }

    /// <summary>
    ///     Позиция закрывающей <c>&gt;</c> с учётом кавычек в атрибутах или -1, если тега нет в пределах лимита.
    /// </summary>
    private static int FindTagEnd(string html, int position)
    {
        var limit = Math.Min(html.Length, position + MaxTagLength);
        var quote = '\0';
        for (var i = position; i < limit; i++)
        {
            var c = html[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
            else if (c == '<')
            {
                return -1;
            }
        }

        return -1;
    }
}

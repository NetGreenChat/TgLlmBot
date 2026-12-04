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
        while (position < html.Length && (char.IsAsciiLetterOrDigit(html[position]) || html[position] == '-'))
        {
            position++;
        }

        if (position == nameStart || !char.IsAsciiLetter(html[nameStart]))
        {
            return false;
        }

        if (position < html.Length && !char.IsWhiteSpace(html[position]) && html[position] is not ('>' or '/'))
        {
            return false;
        }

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

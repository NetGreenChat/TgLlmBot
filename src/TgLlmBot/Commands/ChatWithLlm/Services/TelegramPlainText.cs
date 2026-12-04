using System;
using System.Collections.Generic;
using System.Text;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

/// <summary>
///     Запасной путь доставки ответа: обычный текст без разметки, нарезанный под лимит Telegram.
/// </summary>
/// <remarks>
///     Нужен, когда Telegram отверг часть ответа в MarkdownV2 (не разобрал разметку или часть
///     вышла длиннее лимита): оставшиеся части уходят обычным текстом. Разметку при этом
///     снимаем, а не шлём как есть - иначе пользователь увидит обратные слэши перед каждой точкой.
/// </remarks>
public static class TelegramPlainText
{
    /// <summary>
    ///     Потолок длины одного сообщения Telegram (в символах UTF-16 - так строже всего).
    /// </summary>
    public const int MessageMaxLength = 4096;

    /// <summary>
    ///     Снимает с текста разметку MarkdownV2: экранирование, маркеры форматирования, ограждения
    ///     кода и цитат. Ссылка превращается в "текст (адрес)".
    /// </summary>
    /// <remarks>
    ///     Разбор терпимый: на вход приходит как раз то, что Telegram разобрать не смог, поэтому
    ///     непарные маркеры просто выбрасываются, а всё остальное остаётся текстом.
    /// </remarks>
    public static string FromMarkdownV2(string markdownV2)
    {
        ArgumentNullException.ThrowIfNull(markdownV2);
        var builder = new StringBuilder(markdownV2.Length);
        AppendPlain(builder, markdownV2);
        return builder.ToString();
    }

    /// <summary>
    ///     Режет текст на сообщения не длиннее <paramref name="maxLength" /> символов: по возможности
    ///     по абзацам, строкам или пробелам и никогда - посреди суррогатной пары (половинка эмодзи -
    ///     невалидный UTF-16, такое сообщение Telegram не примет).
    /// </summary>
    public static IReadOnlyList<string> Split(string text, int maxLength = MessageMaxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 2);
        var chunks = new List<string>();
        var remaining = text.AsSpan().Trim();
        while (remaining.Length > maxLength)
        {
            var cut = FindCut(remaining, maxLength);
            var chunk = remaining[..cut].TrimEnd();
            if (!chunk.IsEmpty)
            {
                chunks.Add(chunk.ToString());
            }

            remaining = remaining[cut..].TrimStart();
        }

        if (!remaining.IsEmpty)
        {
            chunks.Add(remaining.ToString());
        }

        return chunks;
    }

    /// <summary>
    ///     Где резать: последний разрыв абзаца, строки или пробел во второй половине окна,
    ///     а если таких нет - ровно по лимиту, но не между половинками суррогатной пары.
    /// </summary>
    private static int FindCut(ReadOnlySpan<char> text, int maxLength)
    {
        var window = text[..maxLength];
        var half = maxLength / 2;
        var paragraph = window.LastIndexOf("\n\n");
        if (paragraph >= half)
        {
            return paragraph;
        }

        var line = window.LastIndexOf('\n');
        if (line >= half)
        {
            return line;
        }

        var space = window.LastIndexOf(' ');
        if (space >= half)
        {
            return space;
        }

        return char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
    }

    private static void AppendPlain(StringBuilder builder, string text)
    {
        var i = 0;
        // Начало строки: маркер цитаты «>» (и «**>» у раскрывающейся) значим только здесь
        var lineStart = true;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                // Экранировать в MarkdownV2 можно любой символ - остаётся он сам
                builder.Append(text[i + 1]);
                i += 2;
                lineStart = false;
                continue;
            }

            if (text.AsSpan(i).StartsWith("```"))
            {
                i = AppendPre(builder, text, i + 3);
                lineStart = false;
                continue;
            }

            if (c == '`')
            {
                i = AppendCode(builder, text, i + 1);
                lineStart = false;
                continue;
            }

            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[' && TryParseLink(text, i + 1, out var emojiLabel, out _, out var emojiEnd))
            {
                // Свой эмодзи или дата: ![👍](tg://emoji?id=...) - остаётся только сам текст
                AppendPlain(builder, emojiLabel);
                i = emojiEnd;
                lineStart = false;
                continue;
            }

            if (c == '[' && TryParseLink(text, i, out var label, out var url, out var linkEnd))
            {
                var plainLabel = FromMarkdownV2(label);
                builder.Append(plainLabel);
                if (IsWebUrl(url) && !string.Equals(plainLabel.Trim(), url, StringComparison.Ordinal))
                {
                    builder.Append(" (").Append(url).Append(')');
                }

                i = linkEnd;
                lineStart = false;
                continue;
            }

            if (c is '*' or '_' or '~')
            {
                // Маркеры жирного, курсива, подчёркивания и зачёркивания
                i++;
                continue;
            }

            if (c == '|' && i + 1 < text.Length && text[i + 1] == '|')
            {
                // Спойлер и конец раскрывающейся цитаты
                i += 2;
                continue;
            }

            if (c == '>' && lineStart)
            {
                i++;
                continue;
            }

            builder.Append(c);
            lineStart = c == '\n';
            i++;
        }
    }

    /// <summary>
    ///     Блок кода: язык после открывающего ограждения отбрасывается, содержимое - как есть.
    /// </summary>
    /// <returns>Позиция сразу за закрывающим ограждением.</returns>
    private static int AppendPre(StringBuilder builder, string text, int start)
    {
        var i = start;
        var lineLength = text.AsSpan(i).IndexOf('\n');
        if (lineLength >= 0)
        {
            var language = text.AsSpan(i, lineLength);
            if (language.IsEmpty || language.IndexOfAny(' ', '`') < 0)
            {
                i += lineLength + 1;
            }
        }

        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                builder.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (text.AsSpan(i).StartsWith("```"))
            {
                return i + 3;
            }

            builder.Append(text[i]);
            i++;
        }

        return i;
    }

    /// <summary>
    ///     Код в строке: содержимое до закрывающей обратной кавычки.
    /// </summary>
    /// <returns>Позиция сразу за закрывающей кавычкой.</returns>
    private static int AppendCode(StringBuilder builder, string text, int start)
    {
        var i = start;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                builder.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (text[i] == '`')
            {
                return i + 1;
            }

            builder.Append(text[i]);
            i++;
        }

        return i;
    }

    /// <summary>
    ///     Ссылка вида <c>[текст](адрес)</c>, начиная с открывающей квадратной скобки.
    /// </summary>
    private static bool TryParseLink(string text, int start, out string label, out string url, out int end)
    {
        label = string.Empty;
        url = string.Empty;
        end = start;
        var depth = 0;
        var i = start;
        var labelEnd = -1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\')
            {
                i += 2;
                continue;
            }

            if (c == '[')
            {
                depth++;
            }
            else if (c == ']')
            {
                depth--;
                if (depth == 0)
                {
                    labelEnd = i;
                    break;
                }
            }
            else if (c == '\n')
            {
                return false;
            }

            i++;
        }

        if (labelEnd < 0 || labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(')
        {
            return false;
        }

        var urlBuilder = new StringBuilder();
        i = labelEnd + 2;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                urlBuilder.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == ')')
            {
                label = text.Substring(start + 1, labelEnd - start - 1);
                url = urlBuilder.ToString();
                end = i + 1;
                return true;
            }

            if (c == '\n')
            {
                return false;
            }

            urlBuilder.Append(c);
            i++;
        }

        return false;
    }

    private static bool IsWebUrl(string url)
    {
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}

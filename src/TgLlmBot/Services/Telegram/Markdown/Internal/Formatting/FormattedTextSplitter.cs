using System;
using System.Collections.Generic;
using System.Globalization;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Режет <see cref="FormattedText" /> на сообщения MarkdownV2, каждое не длиннее заданного лимита и не больше чем
///     с <see cref="MaxEntityCount" /> сущностями.
/// </summary>
/// <remarks>
///     Резать стараемся по самой крупной подходящей границе: между блоками, затем между пунктами списка и абзацами
///     внутри блоков, затем по строкам (в том числе строкам кода), затем по словам и, если ничего не осталось,
///     между графемами. Блок, который целиком помещается в отдельное сообщение, не дробится - он уходит в следующее
///     сообщение. Блок длиннее лимита дробится по более мелким границам. Сущности, разрезанные границей сообщения,
///     закрываются в конце одного сообщения и открываются заново в начале следующего (блок кода - со своим языком,
///     цитата - с <c>&gt;</c>). Длина считается по готовому тексту MarkdownV2, так что лимит соблюдается точно,
///     а видимый текст после разбора Telegram всегда не длиннее него. Разрез никогда не попадает внутрь
///     экранирования <c>\x</c>, суррогатной пары или графемы: режем только видимый текст и только между графемами.
///     Сообщение, в котором сущностей больше, чем Telegram сохраняет, считается не поместившимся так же, как слишком
///     длинное, - и режется раньше.
/// </remarks>
internal static class FormattedTextSplitter
{
    /// <summary>
    ///     Приоритет границы строки (меньше - лучше). Больше любого приоритета границы блока.
    /// </summary>
    private const int LineBreakPriority = 1_000;

    /// <summary>
    ///     Приоритет границы слова.
    /// </summary>
    private const int WordBreakPriority = 2_000;

    /// <summary>
    ///     Минимальный лимит, при котором всегда можно отрезать хотя бы один символ (экранированный символ
    ///     или суррогатная пара занимают 2 позиции UTF-16).
    /// </summary>
    public const int MinimumLimit = 2;

    /// <summary>
    ///     Больше сущностей в одном сообщении Telegram не сохраняет (MAX_USER_ENTITY_COUNT в tdlib): лишние молча
    ///     отбрасываются, и конец сообщения остался бы без форматирования и без ссылок.
    /// </summary>
    public const int MaxEntityCount = 100;

    /// <summary>
    ///     Режет сообщение на части в MarkdownV2 длиной не больше <paramref name="limit" /> символов UTF-16 каждая.
    ///     Части без видимого текста не создаются.
    /// </summary>
    public static string[] Split(FormattedText text, int limit)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, MinimumLimit);
        var parts = new List<string>();
        var position = 0;
        while (true)
        {
            var start = text.SkipLeadingWhitespace(position);
            if (start >= text.Length)
            {
                break;
            }

            var end = text.TrimEnd(start, text.Length);
            var whole = Serialize(text, start, end, limit);
            if (whole is not null)
            {
                if (text.HasVisibleText(start, end))
                {
                    parts.Add(whole);
                }

                break;
            }

            var furthest = FindFurthestFit(text, start, limit);
            if (furthest <= start)
            {
                // Даже одна графема с открывающими и закрывающими маркерами не помещается (огромный URL ссылки
                // или лимит меньше разметки) - этот кусок уходит без форматирования
                position = AddPlainPart(text, start, limit, parts);
                continue;
            }

            var cut = ChooseCut(text, start, furthest, limit);
            var partEnd = text.TrimEnd(start, cut);
            var part = Serialize(text, start, partEnd, limit);
            if (part is null)
            {
                // Длина почти монотонна по позиции разреза, но не строго (разделитель "**" между маркерами),
                // а furthest уже проверен
                cut = furthest;
                partEnd = text.TrimEnd(start, cut);
                part = Serialize(text, start, partEnd, limit) ?? string.Empty;
            }

            if (part.Length > 0 && text.HasVisibleText(start, partEnd))
            {
                parts.Add(part);
            }

            position = cut;
        }

        return parts.ToArray();
    }

    private static string? Serialize(FormattedText text, int start, int end, int limit)
    {
        return MarkdownV2Serializer.Serialize(text, start, end, limit, MaxEntityCount);
    }

    private static bool Fits(FormattedText text, int start, int end, int limit)
    {
        return Serialize(text, start, text.TrimEnd(start, end), limit) is not null;
    }

    /// <summary>
    ///     Самая дальняя граница графемы, до которой фрагмент с <paramref name="start" /> помещается в лимит.
    ///     Возвращает <paramref name="start" />, если не помещается ничего.
    /// </summary>
    private static int FindFurthestFit(FormattedText text, int start, int limit)
    {
        var low = start;
        var high = text.Length;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (Fits(text, start, middle, limit))
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        var boundary = FindLastGraphemeBoundary(text.Text, start, low);
        while (boundary > start && !Fits(text, start, boundary, limit))
        {
            boundary = FindLastGraphemeBoundary(text.Text, start, boundary - 1);
        }

        return boundary;
    }

    /// <summary>
    ///     Последняя граница графемы в (<paramref name="start" />, <paramref name="max" />] или <paramref name="start" />, если таких нет.
    /// </summary>
    private static int FindLastGraphemeBoundary(string text, int start, int max)
    {
        var last = start;
        var position = start;
        while (position < text.Length)
        {
            var next = position + StringInfo.GetNextTextElementLength(text, position);
            if (next > max)
            {
                break;
            }

            last = next;
            position = next;
        }

        return last;
    }

    /// <summary>
    ///     Выбирает место разреза в (<paramref name="start" />, <paramref name="furthest" />].
    /// </summary>
    private static int ChooseCut(FormattedText text, int start, int furthest, int limit)
    {
        foreach (var level in GetLevels(text, start, furthest))
        {
            var cut = FindLastBreak(text, start, furthest, level);
            if (cut <= start)
            {
                continue;
            }

            // Кусок, который начинается в месте разреза и тянется до следующей границы того же уровня:
            // если он целиком влезает в следующее сообщение, режем здесь и не дробим его
            var unitStart = text.SkipLeadingWhitespace(cut);
            var unitEnd = FindNextBreak(text, furthest, level, (int) Math.Min(unitStart + (2L * limit), int.MaxValue - 1));
            if (unitStart >= Math.Min(unitEnd, text.Length) || (unitEnd <= text.Length && Fits(text, unitStart, unitEnd, limit)))
            {
                return cut;
            }

            // Кусок длиннее сообщения - его всё равно придётся дробить. Если текущее сообщение уже заполнено
            // хотя бы наполовину (по длине или по числу сущностей), начинаем кусок со следующего, иначе дозаполняем
            // текущее его началом
            var filledEnd = text.TrimEnd(start, cut);
            var filled = Serialize(text, start, filledEnd, limit);
            if (filled is not null && (filled.Length * 2 >= limit || MarkdownV2Serializer.Serialize(text, start, filledEnd, limit, MaxEntityCount / 2) is null))
            {
                return cut;
            }
        }

        return furthest;
    }

    /// <summary>
    ///     Уровни границ от крупных к мелким: приоритеты границ блоков в диапазоне, затем строки, затем слова.
    /// </summary>
    private static List<int> GetLevels(FormattedText text, int start, int furthest)
    {
        var levels = new SortedSet<int>();
        var breaks = text.Breaks;
        for (var i = FindFirstBreakAfter(breaks, start); i < breaks.Count && breaks[i].Position <= furthest; i++)
        {
            levels.Add(Math.Min(breaks[i].Priority, LineBreakPriority - 1));
        }

        var result = new List<int>(levels)
        {
            LineBreakPriority,
            WordBreakPriority
        };
        return result;
    }

    private static bool IsBreakAt(FormattedText text, int position, int level)
    {
        if (position <= 0 || position >= text.Length)
        {
            return false;
        }

        var previous = text.Text[position - 1];
        if (level >= LineBreakPriority && previous == '\n')
        {
            return true;
        }

        return level >= WordBreakPriority && char.IsWhiteSpace(previous) && !char.IsWhiteSpace(text.Text[position]);
    }

    /// <summary>
    ///     Самая дальняя граница уровня не хуже <paramref name="level" /> в (<paramref name="start" />, <paramref name="furthest" />].
    /// </summary>
    private static int FindLastBreak(FormattedText text, int start, int furthest, int level)
    {
        var best = start;
        var breaks = text.Breaks;
        for (var i = FindFirstBreakAfter(breaks, furthest) - 1; i >= 0 && breaks[i].Position > start; i--)
        {
            if (breaks[i].Priority <= level)
            {
                best = breaks[i].Position;
                break;
            }
        }

        if (level >= LineBreakPriority)
        {
            for (var position = furthest; position > best; position--)
            {
                if (IsBreakAt(text, position, level))
                {
                    return position;
                }
            }
        }

        return best;
    }

    /// <summary>
    ///     Ближайшая граница уровня не хуже <paramref name="level" /> после <paramref name="after" />, но не дальше
    ///     <paramref name="maxPosition" />. Конец текста тоже граница. Если ничего не нашлось - <see cref="int.MaxValue" />.
    /// </summary>
    private static int FindNextBreak(FormattedText text, int after, int level, int maxPosition)
    {
        var best = int.MaxValue;
        var breaks = text.Breaks;
        for (var i = FindFirstBreakAfter(breaks, after); i < breaks.Count && breaks[i].Position <= maxPosition; i++)
        {
            if (breaks[i].Priority <= level)
            {
                best = breaks[i].Position;
                break;
            }
        }

        if (level >= LineBreakPriority)
        {
            var scanEnd = Math.Min(Math.Min(best, maxPosition), text.Length);
            for (var position = after + 1; position < scanEnd; position++)
            {
                if (IsBreakAt(text, position, level))
                {
                    return position;
                }
            }
        }

        if (best == int.MaxValue && text.Length <= maxPosition)
        {
            best = text.Length;
        }

        return best;
    }

    private static int FindFirstBreakAfter(IReadOnlyList<TextBreak> breaks, int position)
    {
        var low = 0;
        var high = breaks.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (breaks[middle].Position <= position)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>
    ///     Отрезает кусок без форматирования (только экранирование) и возвращает позицию, с которой продолжать.
    /// </summary>
    private static int AddPlainPart(FormattedText text, int start, int limit, List<string> parts)
    {
        var source = text.Text;
        var position = start;
        var length = 0;
        while (position < source.Length)
        {
            var elementLength = StringInfo.GetNextTextElementLength(source, position);
            var cost = MarkdownV2Serializer.GetPlainLength(source.AsSpan(position, elementLength));
            if (length + cost > limit)
            {
                break;
            }

            length += cost;
            position += elementLength;
        }

        if (position == start)
        {
            // Графема длиннее лимита (например, буква с сотней диакритик) - режем её по кодовым точкам
            while (position < source.Length)
            {
                var codePointLength = char.IsHighSurrogate(source[position]) && position + 1 < source.Length && char.IsLowSurrogate(source[position + 1]) ? 2 : 1;
                var cost = MarkdownV2Serializer.GetPlainLength(source.AsSpan(position, codePointLength));
                if (length + cost > limit)
                {
                    break;
                }

                length += cost;
                position += codePointLength;
            }
        }

        var end = text.TrimEnd(start, position);
        if (text.HasVisibleText(start, end))
        {
            parts.Add(MarkdownV2Serializer.SerializePlain(source, start, end));
        }

        return position;
    }
}

using System;
using System.Collections.Generic;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Сообщение в виде, не зависящем от синтаксиса MarkdownV2: видимый текст, сущности форматирования поверх него
///     и удобные места для разрезания на части.
/// </summary>
/// <remarks>
///     Сущности правильно вложены друг в друга и отсортированы по началу, а при равном начале - внешняя раньше
///     внутренней. Поэтому сущности, накрывающие любую позицию, образуют цепочку предков в дереве вложенности.
/// </remarks>
internal sealed class FormattedText
{
    private readonly (int Start, int End)[] _codeRanges;
    private readonly int[] _parents;

    /// <summary>
    ///     Создаёт сообщение.
    /// </summary>
    /// <param name="text">Видимый текст.</param>
    /// <param name="entities">Правильно вложенные сущности, отсортированные по началу (внешняя раньше внутренней).</param>
    /// <param name="breaks">Места для разрезания, по возрастанию позиции.</param>
    public FormattedText(string text, TelegramEntity[] entities, TextBreak[] breaks)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(breaks);
        Text = text;
        Entities = entities;
        Breaks = breaks;
        _parents = ComputeParents(entities);
        _codeRanges = CollectCodeRanges(entities);
    }

    /// <summary>
    ///     Видимый текст.
    /// </summary>
    public string Text { get; }

    /// <summary>
    ///     Длина видимого текста в UTF-16.
    /// </summary>
    public int Length => Text.Length;

    /// <summary>
    ///     Сущности форматирования.
    /// </summary>
    public IReadOnlyList<TelegramEntity> Entities { get; }

    /// <summary>
    ///     Места для разрезания на части, по возрастанию позиции.
    /// </summary>
    public IReadOnlyList<TextBreak> Breaks { get; }

    /// <summary>
    ///     Индекс первой сущности, которая начинается не раньше <paramref name="position" />.
    /// </summary>
    public int FindFirstEntityStartingAtOrAfter(int position)
    {
        var low = 0;
        var high = Entities.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (Entities[middle].Start < position)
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
    ///     Индексы сущностей, которые начались раньше <paramref name="position" /> и ещё не закончились, от внешней к внутренней.
    /// </summary>
    public List<int> GetEntitiesSpanning(int position)
    {
        var result = new List<int>();
        for (var index = FindFirstEntityStartingAtOrAfter(position) - 1; index >= 0; index = _parents[index])
        {
            if (Entities[index].End > position)
            {
                result.Add(index);
            }
        }

        result.Reverse();
        return result;
    }

    /// <summary>
    ///     Находится ли позиция внутри кода (в строке или блоком).
    /// </summary>
    public bool IsInsideCode(int position)
    {
        var low = 0;
        var high = _codeRanges.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_codeRanges[middle].Start <= position)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low > 0 && position < _codeRanges[low - 1].End;
    }

    /// <summary>
    ///     Пропускает пробельные символы с позиции <paramref name="position" />, с которых не стоит начинать сообщение.
    ///     Пробелы внутри кода значимы (это отступы) и не пропускаются, переводы строк пропускаются всегда.
    /// </summary>
    public int SkipLeadingWhitespace(int position)
    {
        while (position < Text.Length)
        {
            var c = Text[position];
            if (c != '\n' && (!char.IsWhiteSpace(c) || IsInsideCode(position)))
            {
                break;
            }

            position++;
        }

        return position;
    }

    /// <summary>
    ///     Отбрасывает пробельные символы в конце диапазона [<paramref name="start" />, <paramref name="end" />).
    /// </summary>
    public int TrimEnd(int start, int end)
    {
        while (end > start && char.IsWhiteSpace(Text[end - 1]))
        {
            end--;
        }

        return end;
    }

    /// <summary>
    ///     Есть ли в диапазоне хоть один непробельный символ.
    /// </summary>
    public bool HasVisibleText(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (!char.IsWhiteSpace(Text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static int[] ComputeParents(TelegramEntity[] entities)
    {
        var parents = new int[entities.Length];
        var stack = new Stack<int>();
        for (var i = 0; i < entities.Length; i++)
        {
            while (stack.Count > 0 && entities[stack.Peek()].End <= entities[i].Start)
            {
                stack.Pop();
            }

            parents[i] = stack.Count > 0 ? stack.Peek() : -1;
            stack.Push(i);
        }

        return parents;
    }

    private static (int Start, int End)[] CollectCodeRanges(TelegramEntity[] entities)
    {
        var ranges = new List<(int Start, int End)>();
        foreach (var entity in entities)
        {
            if (entity.Type is TelegramEntityType.Code or TelegramEntityType.Pre)
            {
                ranges.Add((entity.Start, entity.End));
            }
        }

        return ranges.ToArray();
    }
}

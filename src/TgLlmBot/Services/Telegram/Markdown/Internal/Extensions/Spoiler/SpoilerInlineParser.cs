using System;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Spoiler;

/// <summary>
///     Решает, кому отдать символ <c>|</c>: разбору спойлеров или разбору таблиц.
/// </summary>
/// <remarks>
///     Сам спойлер <c>||текст||</c> разбирает <see cref="EmphasisInlineParser" /> как выделение с разделителем <c>||</c> - по правилам
///     CommonMark для разделителей: открывающий <c>||</c> должен стоять перед непробельным символом, закрывающий - после
///     непробельного, и внутри слова они не работают. Поэтому <c>if a || b then c || d</c> остаётся текстом, а внутри спойлера
///     работает обычная разметка. Этот парсер стоит в конвейере раньше парсера таблиц и просто не трогает абзацы, похожие
///     на таблицу (есть строка-разделитель заголовка вида <c>|---|---|</c>): там <c>||</c> - это граница пустой ячейки,
///     а не спойлер.
/// </remarks>
public sealed class SpoilerInlineParser : InlineParser
{
    private static readonly object TableParagraph = new();
    private static readonly object RegularParagraph = new();

    private readonly EmphasisInlineParser _emphasisParser;

    /// <summary>
    ///     Создаёт парсер, который отдаёт спойлеры <paramref name="emphasisParser" />.
    /// </summary>
    public SpoilerInlineParser(EmphasisInlineParser emphasisParser)
    {
        ArgumentNullException.ThrowIfNull(emphasisParser);
        _emphasisParser = emphasisParser;
        OpeningCharacters = ['|'];
    }

    /// <inheritdoc />
    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        ArgumentNullException.ThrowIfNull(processor);
        if (IsTableParagraph(processor, slice))
        {
            return false;
        }

        return _emphasisParser.Match(processor, ref slice);
    }

    private bool IsTableParagraph(InlineProcessor processor, StringSlice slice)
    {
        if (processor.Block is not ParagraphBlock)
        {
            // Заголовки и прочие блоки таблицей быть не могут
            return false;
        }

        // Ответ кешируется на время разбора текущего абзаца (Markdig очищает состояния парсеров перед каждым блоком)
        ref var state = ref processor.ParserStates[Index];
        state ??= ContainsHeaderSeparatorLine(slice) ? TableParagraph : RegularParagraph;
        return ReferenceEquals(state, TableParagraph);
    }

    /// <summary>
    ///     Есть ли от текущей строки до конца абзаца строка-разделитель заголовка таблицы. Первый <c>|</c> абзаца
    ///     всегда стоит не ниже строки заголовка, так что разделитель, если он есть, окажется в просмотренном диапазоне.
    /// </summary>
    private static bool ContainsHeaderSeparatorLine(StringSlice slice)
    {
        var text = slice.Text;
        var lineStart = slice.Start;
        while (lineStart > 0 && text[lineStart - 1] != '\n')
        {
            lineStart--;
        }

        var end = Math.Min(slice.End, text.Length - 1);
        while (lineStart <= end)
        {
            var lineEnd = lineStart;
            while (lineEnd <= end && text[lineEnd] != '\n')
            {
                lineEnd++;
            }

            if (IsHeaderSeparatorLine(text.AsSpan(lineStart, lineEnd - lineStart)))
            {
                return true;
            }

            lineStart = lineEnd + 1;
        }

        return false;
    }

    private static bool IsHeaderSeparatorLine(ReadOnlySpan<char> line)
    {
        var hasPipe = false;
        var hasDash = false;
        foreach (var c in line)
        {
            switch (c)
            {
                case '|':
                    hasPipe = true;
                    break;
                case '-':
                    hasDash = true;
                    break;
                case ' ' or '\t' or ':' or '\r':
                    break;
                default:
                    return false;
            }
        }

        return hasPipe && hasDash;
    }
}

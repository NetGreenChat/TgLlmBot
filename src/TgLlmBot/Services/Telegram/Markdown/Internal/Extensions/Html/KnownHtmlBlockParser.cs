using System;
using Markdig.Parsers;
using TgLlmBot.Services.Telegram.Markdown.Internal.Html;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Html;

/// <summary>
///     Разбор HTML-блоков, который не принимает за HTML незнакомые теги.
/// </summary>
/// <remarks>
///     По CommonMark строка из одного тега (<c>&lt;filename&gt;</c>, <c>&lt;T&gt;</c>) открывает HTML-блок до ближайшей пустой
///     строки, и всё в нём - сырой HTML: переводы строк схлопываются в пробелы, как в браузере, а сам «тег» пропадает.
///     Строка, которая начинается с тега, не известного <see cref="HtmlTagNames" />, HTML-блок не открывает и остаётся
///     обычным текстом Markdown, а тег в ней показывается как написан. Комментарии, объявления и известные теги
///     разбираются как обычно. Исключение - открывающие <c>&lt;script&gt;</c>, <c>&lt;style&gt;</c> и <c>&lt;textarea&gt;</c>:
///     внутри них код, а не Markdown, поэтому блок до закрывающего тега остаётся целым (рендерер покажет его блоком кода).
///     Но только если закрывающий тег дальше в тексте есть: такой блок кончается лишь на нём, и строка вроде
///     «&lt;style&gt; задаёт стили» без него забрала бы в блок весь остаток ответа.
/// </remarks>
internal sealed class KnownHtmlBlockParser : HtmlBlockParser
{
    /// <summary>
    ///     Закрывающие теги, которыми кончается блок <c>&lt;script&gt;</c>, <c>&lt;style&gt;</c>, <c>&lt;textarea&gt;</c>
    ///     (и <c>&lt;pre&gt;</c>): CommonMark закрывает такой блок на первой строке с любым из них.
    /// </summary>
    private static readonly string[] RawTextBlockEnds = ["</script>", "</pre>", "</style>", "</textarea>"];

    /// <summary>
    ///     Ключ, под которым у документа запоминается позиция последнего закрывающего тега из <see cref="RawTextBlockEnds" />.
    /// </summary>
    private static readonly object LastRawTextBlockEndKey = new();

    /// <inheritdoc />
    public override BlockState TryOpen(BlockProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var line = processor.Line;
        var name = HtmlTagParser.ReadTagName(line.AsSpan());
        if (name is not null && !HtmlTagNames.IsKnown(name))
        {
            var isRawTextBlock = HtmlTagNames.IsRawText(name) && line.PeekChar() != '/' && FindLastRawTextBlockEnd(processor) >= line.Start;
            if (!isRawTextBlock)
            {
                return BlockState.None;
            }
        }

        return base.TryOpen(processor);
    }

    /// <summary>
    ///     Позиция последнего в документе закрывающего тега, которым кончается блок с сырым текстом, или -1.
    ///     Считается один раз на документ.
    /// </summary>
    private static int FindLastRawTextBlockEnd(BlockProcessor processor)
    {
        if (processor.Document.GetData(LastRawTextBlockEndKey) is int cached)
        {
            return cached;
        }

        var text = processor.Line.Text;
        var last = -1;
        foreach (var end in RawTextBlockEnds)
        {
            last = Math.Max(last, text.LastIndexOf(end, StringComparison.OrdinalIgnoreCase));
        }

        processor.Document.SetData(LastRawTextBlockEndKey, last);
        return last;
    }
}

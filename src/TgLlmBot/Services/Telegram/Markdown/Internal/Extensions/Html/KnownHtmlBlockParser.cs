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
///     разбираются как обычно.
/// </remarks>
internal sealed class KnownHtmlBlockParser : HtmlBlockParser
{
    /// <inheritdoc />
    public override BlockState TryOpen(BlockProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var name = HtmlTagParser.ReadTagName(processor.Line.AsSpan());
        if (name is not null && !HtmlTagNames.IsKnown(name))
        {
            return BlockState.None;
        }

        return base.TryOpen(processor);
    }
}

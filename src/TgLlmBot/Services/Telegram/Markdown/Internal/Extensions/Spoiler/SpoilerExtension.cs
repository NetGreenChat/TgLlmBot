using System;
using Markdig;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Spoiler;

/// <summary>
///     Спойлеры в синтаксисе Telegram: <c>||текст||</c>.
/// </summary>
/// <remarks>
///     Спойлер разбирается как выделение (<see cref="Markdig.Syntax.Inlines.EmphasisInline" /> с разделителем <c>|</c>, ровно два символа),
///     поэтому подчиняется тем же правилам, что <c>**жирный**</c>, и может содержать другую разметку.
///     Как он выглядит в Telegram, решает <see cref="TelegramMarkdownRenderer" />, HTML-рендерер Markdig здесь не используется.
/// </remarks>
public sealed class SpoilerExtension : IMarkdownExtension
{
    /// <inheritdoc />
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var emphasisParser = pipeline.InlineParsers.FindExact<EmphasisInlineParser>();
        if (emphasisParser is null)
        {
            return;
        }

        if (!emphasisParser.EmphasisDescriptors.Exists(static descriptor => descriptor.Character == '|'))
        {
            emphasisParser.EmphasisDescriptors.Add(new('|', 2, 2, false));
        }

        if (!pipeline.InlineParsers.Contains<SpoilerInlineParser>())
        {
            // Раньше парсера таблиц (он вставляется перед разбором выделений), иначе тот заберёт все '|'
            pipeline.InlineParsers.InsertBefore<LinkInlineParser>(new SpoilerInlineParser(emphasisParser));
        }
    }

    /// <inheritdoc />
    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(renderer);
    }
}

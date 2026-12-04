using System;
using Markdig;
using Markdig.Parsers;
using Markdig.Renderers;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Html;

/// <summary>
///     HTML-блоки открываются только известными тегами (см. <see cref="KnownHtmlBlockParser" />).
/// </summary>
internal sealed class KnownHtmlBlockExtension : IMarkdownExtension
{
    /// <inheritdoc />
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!pipeline.BlockParsers.Contains<KnownHtmlBlockParser>())
        {
            pipeline.BlockParsers.Replace<HtmlBlockParser>(new KnownHtmlBlockParser());
        }
    }

    /// <inheritdoc />
    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(renderer);
    }
}

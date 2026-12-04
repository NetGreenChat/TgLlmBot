using System;
using Markdig;
using TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Html;
using TgLlmBot.Services.Telegram.Markdown.Internal.Extensions.Spoiler;

namespace TgLlmBot.Services.Telegram.Markdown.Internal;

public static class MarkdownPipelineBuilderExtensions
{
    /// <summary>
    ///     Включает спойлеры Telegram <c>||текст||</c>.
    /// </summary>
    public static MarkdownPipelineBuilder UseSpoilers(this MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var extensions = pipeline.Extensions;

        if (!extensions.Contains<SpoilerExtension>())
        {
            extensions.Add(new SpoilerExtension());
        }

        return pipeline;
    }

    /// <summary>
    ///     HTML-блок открывается только известным тегом: строка вида <c>&lt;filename&gt;</c> остаётся текстом Markdown.
    /// </summary>
    public static MarkdownPipelineBuilder UseKnownHtmlBlocks(this MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var extensions = pipeline.Extensions;

        if (!extensions.Contains<KnownHtmlBlockExtension>())
        {
            extensions.Add(new KnownHtmlBlockExtension());
        }

        return pipeline;
    }
}

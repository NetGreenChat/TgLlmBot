using System;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using TgLlmBot.Services.Telegram.Markdown.Internal;
using TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;
using TgLlmBot.Utils;

namespace TgLlmBot.Services.Telegram.Markdown;

/// <summary>
///     Converts Markdown to Telegram MarkdownV2 format with proper escaping.
/// </summary>
/// <remarks>
///     В конвейере Markdig только то, что имеет смысл в Telegram: спойлеры, зачёркивание, таблицы, чек-листы,
///     автоссылки, GitHub-алерты. Расширения, которым в Telegram ничего не соответствует и которые молча съедают текст
///     (generic attributes съедал <c>{username}</c> и аргументы LaTeX, custom containers - <c>std::vector</c>,
///     list extras - инициалы «J. K.», definition lists - термин), не подключаются. HTML-блок открывается только
///     известным тегом: строка <c>&lt;filename&gt;</c> или <c>&lt;T&gt;</c> - это текст, а не HTML.
/// </remarks>
public class DefaultTelegramMarkdownConverter : ITelegramMarkdownConverter
{
    /// <summary>
    ///     Максимальная длина текста сообщения в Telegram (после разбора разметки).
    /// </summary>
    private const int TelegramMessageLengthLimit = 4096;

    private static readonly MarkdownPipeline MarkdownPipeline = new MarkdownPipelineBuilder()
        .UseSpoilers()
        .UseKnownHtmlBlocks()
        .UseAlertBlocks()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseGridTables()
        .UseMediaLinks()
        .UsePipeTables()
        .UseTaskLists()
        .UseAutoLinks()
        .Build();

    /// <inheritdoc />
    public string[] ConvertToPartedTelegramMarkdown(string normalMarkdown, int partLengthLimit)
    {
        ArgumentNullException.ThrowIfNull(normalMarkdown);
        ArgumentOutOfRangeException.ThrowIfLessThan(partLengthLimit, FormattedTextSplitter.MinimumLimit);
        var text = Render(normalMarkdown);
        return FormattedTextSplitter.Split(text, Math.Min(partLengthLimit, TelegramMessageLengthLimit));
    }

    /// <inheritdoc />
    public string ConvertToSolidTelegramMarkdown(string normalMarkdown)
    {
        ArgumentNullException.ThrowIfNull(normalMarkdown);
        var text = Render(normalMarkdown);
        return MarkdownV2Serializer.Serialize(text);
    }

    private static FormattedText Render(string markdown)
    {
        // Одиночные половины суррогатных пар Telegram не примет (это не UTF-8), а '\r' ему не нужен
        var normalized = SurrogatePairSanitizer.SanitizeInvalidUtf16(markdown).ReplaceLineEndings("\n");
        var document = Markdig.Markdown.Parse(normalized, MarkdownPipeline);
        return TelegramMarkdownRenderer.Render(document);
    }
}

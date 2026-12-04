using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;
using TgLlmBot.Services.Telegram.Markdown.Internal;

namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Реальные ответы LLM (Qwen) из каталога Corpus: каждый режется на корректные части не длиннее лимита
///     и не теряет видимого текста.
/// </summary>
public partial class TelegramMarkdownCorpusTests
{
    /// <summary>
    ///     HTML-теги, которые конвертер понимает: их не видно ни в каком рендерере. Любой другой «тег» (<c>List&lt;int&gt;</c>,
    ///     <c>&lt;Enter&gt;</c>, <c>&lt;pod-name&gt;</c>, <c>&lt;input&gt;</c>) - это текст, и его слова должны дойти до пользователя.
    /// </summary>
    private static readonly HashSet<string> KnownHtmlTags = new(StringComparer.Ordinal)
    {
        "a", "abbr", "address", "article", "aside", "b", "bdi", "bdo", "big", "blockquote", "br", "caption", "center", "cite", "code", "col",
        "colgroup", "dd", "del", "details", "dfn", "div", "dl", "dt", "em", "figcaption", "figure", "font", "footer", "h1", "h2", "h3", "h4", "h5",
        "h6", "header", "hgroup", "hr", "i", "img", "ins", "kbd", "li", "main", "mark", "nav", "nobr", "ol", "p", "pre", "q", "rp", "rt", "ruby",
        "s", "samp", "section", "small", "span", "strike", "strong", "sub", "summary", "sup", "table", "tbody", "td", "tfoot", "tg-spoiler", "th",
        "thead", "think", "tr", "tt", "u", "ul", "var", "wbr"
    };

    /// <summary>
    ///     Тот же разбор блоков, что у конвертера: по нему ищутся нумерованные списки.
    /// </summary>
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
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

    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void CorpusResponse_IsSplitIntoValidPartsWithoutLosingText(string fileName)
    {
        var markdown = File.ReadAllText(Path.Combine(FindCorpusDirectory(), fileName));

        var parts = ConversionAssert.Parts(markdown);
        var solid = ConversionAssert.Solid(markdown);

        Assert.NotEmpty(parts);
        // Части вместе - ровно то же, что цельное сообщение: на стыках ничего не теряется и не повторяется
        var partsText = ConversionAssert.VisibleText(parts);
        Assert.Equal(ConversionAssert.WithoutWhitespace(solid.Text), ConversionAssert.WithoutWhitespace(partsText));
        // Все слова исходного текста видны пользователю (кроме служебных: URL, атрибуты известных тегов HTML, метки ссылок),
        // номера пунктов - в том числе
        var visible = partsText + " " + string.Join(" ", parts.SelectMany(static part => part.Entities).Select(static entity => entity.Argument));
        var missing = ConversionAssert.FindMissingWords(StripInvisibleMarkup(markdown), visible);
        Assert.True(missing.Count == 0, "Пропали слова: " + string.Join(", ", missing));
    }

    public static IEnumerable<TheoryDataRow<string>> CorpusFiles()
    {
        return Directory.GetFiles(FindCorpusDirectory(), "*.md")
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .Select(static name => new TheoryDataRow<string>(name!));
    }

    /// <summary>
    ///     Убирает из исходного Markdown то, что и в любом другом рендерере не видно читателю: комментарии и известные
    ///     теги HTML, адреса и заголовки ссылок, определения и метки ссылок. Номера пунктов остаются: они те же, что
    ///     в исходнике, кроме «ленивых» списков (<c>1. 1. 1.</c>) - те нумеруются подряд.
    /// </summary>
    private static string StripInvisibleMarkup(string markdown)
    {
        var text = RenumberLazyLists(markdown.ReplaceLineEndings("\n"));
        text = HtmlCommentRegex().Replace(text, " ");
        text = HtmlTagRegex().Replace(text, static match => KnownHtmlTags.Contains(match.Groups["name"].Value.ToLowerInvariant()) ? " " : match.Value);
        text = LinkReferenceDefinitionRegex().Replace(text, " ");
        text = LinkDestinationRegex().Replace(text, "] ");
        text = LinkLabelRegex().Replace(text, "] ");
        return WebUtility.HtmlDecode(text);
    }

    /// <summary>
    ///     Номера пунктов «ленивого» списка, где у всех пунктов один номер, заменяются теми, что покажет конвертер:
    ///     подряд от этого номера.
    /// </summary>
    private static string RenumberLazyLists(string markdown)
    {
        var replacements = new List<(int Start, int Length, string Number)>();
        foreach (var list in Markdig.Markdown.Parse(markdown, Pipeline).Descendants<ListBlock>())
        {
            var items = list.OfType<ListItemBlock>().ToList();
            if (!list.IsOrdered || items.Count < 2 || items.Exists(item => item.Order != items[0].Order))
            {
                continue;
            }

            for (var i = 0; i < items.Count; i++)
            {
                var start = items[i].Span.Start;
                var length = 0;
                while (start + length < markdown.Length && char.IsAsciiDigit(markdown[start + length]))
                {
                    length++;
                }

                replacements.Add((start, length, (items[0].Order + i).ToString(CultureInfo.InvariantCulture)));
            }
        }

        var text = new StringBuilder(markdown);
        foreach (var (start, length, number) in replacements.OrderByDescending(static replacement => replacement.Start))
        {
            text.Remove(start, length).Insert(start, number);
        }

        return text.ToString();
    }

    /// <summary>
    ///     Каталог с корпусом: рядом с исходником теста, а если исходников по этому пути нет (сборка на другой машине) -
    ///     ищется вверх от каталога сборки.
    /// </summary>
    private static string FindCorpusDirectory([CallerFilePath] string sourceFile = "")
    {
        var nearSource = Path.Combine(Path.GetDirectoryName(sourceFile) ?? string.Empty, "Corpus");
        if (Directory.Exists(nearSource))
        {
            return nearSource;
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "Markdown", "Corpus");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Не найден каталог Markdown/Corpus с ответами LLM");
    }

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex("</?(?<name>[A-Za-z][A-Za-z0-9-]*)[^<>]*>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"^[ \t]{0,3}\[[^\]\n]+\]:[^\n]*$", RegexOptions.Multiline)]
    private static partial Regex LinkReferenceDefinitionRegex();

    [GeneratedRegex(@"\]\((?:[^()\s]|\([^()\s]*\))*(?:\s+""[^""\n]*"")?\)")]
    private static partial Regex LinkDestinationRegex();

    [GeneratedRegex(@"\]\[[^\]\n]*\]")]
    private static partial Regex LinkLabelRegex();
}

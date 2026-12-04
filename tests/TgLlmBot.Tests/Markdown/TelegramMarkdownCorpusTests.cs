using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Реальные ответы LLM (Qwen) из каталога Corpus: каждый режется на корректные части не длиннее лимита
///     и не теряет видимого текста.
/// </summary>
public partial class TelegramMarkdownCorpusTests
{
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
        // Все слова исходного текста видны пользователю (кроме служебных: URL, атрибуты HTML, метки ссылок)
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
    ///     Убирает из исходного Markdown то, что и в любом другом рендерере не видно читателю: комментарии и теги HTML,
    ///     адреса и заголовки ссылок, определения и метки ссылок, номера пунктов (они перенумеровываются).
    /// </summary>
    private static string StripInvisibleMarkup(string markdown)
    {
        var text = HtmlCommentRegex().Replace(markdown, " ");
        text = HtmlTagRegex().Replace(text, " ");
        text = LinkReferenceDefinitionRegex().Replace(text, " ");
        text = LinkDestinationRegex().Replace(text, "] ");
        text = LinkLabelRegex().Replace(text, "] ");
        text = OrderedListMarkerRegex().Replace(text, " ");
        return WebUtility.HtmlDecode(text);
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

    [GeneratedRegex("</?[A-Za-z][^<>]*>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"^[ \t]{0,3}\[[^\]\n]+\]:[^\n]*$", RegexOptions.Multiline)]
    private static partial Regex LinkReferenceDefinitionRegex();

    [GeneratedRegex(@"\]\((?:[^()\s]|\([^()\s]*\))*(?:\s+""[^""\n]*"")?\)")]
    private static partial Regex LinkDestinationRegex();

    [GeneratedRegex(@"\]\[[^\]\n]*\]")]
    private static partial Regex LinkLabelRegex();

    [GeneratedRegex(@"^[ \t>]*\d{1,9}[.)](?=[ \t]|$)", RegexOptions.Multiline)]
    private static partial Regex OrderedListMarkerRegex();
}

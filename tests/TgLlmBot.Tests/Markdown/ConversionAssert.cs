using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TgLlmBot.Services.Telegram.Markdown;

namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Проверки результата конвертера валидатором MarkdownV2 (порт разбора из tdlib).
/// </summary>
internal static partial class ConversionAssert
{
    /// <summary>
    ///     Лимит, с которым режет ответы обработчик чата.
    /// </summary>
    public const int DefaultLimit = 2000;

    /// <summary>
    ///     Лимит Telegram на длину сообщения после разбора разметки.
    /// </summary>
    public const int TelegramLimit = 4096;

    private static readonly DefaultTelegramMarkdownConverter Converter = new();

    /// <summary>
    ///     Конвертирует в одно сообщение и проверяет, что Telegram его разберёт и не выбросит из него ни ссылок,
    ///     ни спойлеров. Возвращает результат разбора.
    /// </summary>
    public static TelegramParseResult Solid(string markdown)
    {
        var output = Converter.ConvertToSolidTelegramMarkdown(markdown);
        AssertCommonInvariants(output);
        var result = TelegramMarkdownV2.Parse(output);
        Assert.True(result.Ok, $"Telegram отверг бы сообщение: {result.Error}\n{output}");
        AssertLinksAndSpoilersKept(result, output);
        return result;
    }

    /// <summary>
    ///     Конвертирует в одно сообщение и в части - с обычным лимитом и с крошечным, когда режется почти всё.
    ///     Проверяет, что всё это Telegram разберёт, части не длиннее лимита и вместе дают тот же видимый текст.
    ///     Возвращает результат разбора цельного сообщения.
    /// </summary>
    public static TelegramParseResult Convert(string markdown)
    {
        var solid = Solid(markdown);
        foreach (var limit in new[] { DefaultLimit, 32 })
        {
            var parts = Parts(markdown, limit);
            Assert.Equal(WithoutWhitespace(solid.Text), WithoutWhitespace(VisibleText(parts)));
        }

        return solid;
    }

    /// <summary>
    ///     Конвертирует в части и проверяет каждую: корректный MarkdownV2 с видимым текстом, не длиннее лимита,
    ///     без сущностей, которые Telegram отбросил бы сверх своих 100, и со всеми ссылками и спойлерами.
    /// </summary>
    public static IReadOnlyList<TelegramParseResult> Parts(string markdown, int limit = DefaultLimit)
    {
        return Parts(markdown, limit, out _);
    }

    /// <summary>
    ///     То же, что <see cref="Parts(string, int)" />, но отдаёт и сами части в MarkdownV2.
    /// </summary>
    public static IReadOnlyList<TelegramParseResult> Parts(string markdown, int limit, out string[] parts)
    {
        parts = Converter.ConvertToPartedTelegramMarkdown(markdown, limit);
        var results = new List<TelegramParseResult>(parts.Length);
        foreach (var part in parts)
        {
            AssertCommonInvariants(part);
            Assert.True(part.Length <= Math.Min(limit, TelegramLimit), string.Create(CultureInfo.InvariantCulture, $"Часть длиннее лимита {limit}: {part.Length}\n{part}"));
            var result = TelegramMarkdownV2.Validate(part);
            Assert.True(result.Ok, $"Telegram отверг бы часть: {result.Error}\n{part}");
            var entityCount = TelegramSentEntities.Count(result.Entities);
            Assert.True(
                entityCount <= TelegramSentEntities.MaxCount,
                string.Create(CultureInfo.InvariantCulture, $"В части {entityCount} сущностей, Telegram сохранит только {TelegramSentEntities.MaxCount}\n{part}"));
            AssertLinksAndSpoilersKept(result, part);
            results.Add(result);
        }

        return results;
    }

    /// <summary>
    ///     После того как tdlib приведёт сущности к своему виду, все ссылки остаются ссылками, а всё под спойлером -
    ///     под спойлером (код внутри ссылки съел бы ссылку, код внутри спойлера - спойлер).
    /// </summary>
    private static void AssertLinksAndSpoilersKept(TelegramParseResult result, string message)
    {
        var shown = TelegramSentEntities.Fix(result.Entities);
        foreach (var entity in result.Entities)
        {
            if (entity.Type == TelegramParsedEntityType.TextUrl)
            {
                Assert.True(shown.Contains(entity), $"Telegram выбросил бы ссылку «{result.Text.Substring(entity.Offset, entity.Length)}»\n{message}");
            }
            else if (entity.Type == TelegramParsedEntityType.Spoiler)
            {
                for (var position = entity.Offset; position < entity.Offset + entity.Length; position++)
                {
                    var hidden = char.IsWhiteSpace(result.Text[position]) || shown.Exists(spoiler => spoiler.Type == TelegramParsedEntityType.Spoiler && spoiler.Offset <= position && position < spoiler.Offset + spoiler.Length);
                    Assert.True(hidden, $"Telegram снял бы спойлер с «{result.Text[position]}» на позиции {position}\n{message}");
                }
            }
        }
    }

    /// <summary>
    ///     Видимый текст всех частей подряд.
    /// </summary>
    public static string VisibleText(IEnumerable<TelegramParseResult> parts)
    {
        return string.Join("\n", parts.Select(static part => part.Text));
    }

    /// <summary>
    ///     Текст без пробельных символов - для сравнения видимого текста частей и цельного сообщения.
    /// </summary>
    public static string WithoutWhitespace(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    /// <summary>
    ///     Слова (буквы и цифры) текста в нижнем регистре с количеством вхождений.
    /// </summary>
    public static Dictionary<string, int> CountWords(string text)
    {
        var words = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match match in WordRegex().Matches(text))
        {
            var word = match.Value.ToLowerInvariant();
            words[word] = words.GetValueOrDefault(word) + 1;
        }

        return words;
    }

    /// <summary>
    ///     Слова <paramref name="expected" />, которых (с учётом количества) нет в <paramref name="actual" />.
    /// </summary>
    public static List<string> FindMissingWords(string expected, string actual)
    {
        var actualWords = CountWords(actual);
        var missing = new List<string>();
        foreach (var (word, count) in CountWords(expected))
        {
            var actualCount = actualWords.GetValueOrDefault(word);
            if (actualCount < count)
            {
                missing.Add(string.Create(CultureInfo.InvariantCulture, $"{word} x{count - actualCount}"));
            }
        }

        return missing;
    }

    private static void AssertCommonInvariants(string output)
    {
        Assert.False(TelegramMarkdownV2.HasLoneSurrogate(output), "В результате одиночная половина суррогатной пары");
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();
}

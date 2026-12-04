using System.Diagnostics;
using System.Globalization;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using TgLlmBot.Services.Telegram.Markdown;

namespace TgLlmBot.Tests.Markdown;

public class TelegramMarkdownConverterTests
{
    private static readonly DefaultTelegramMarkdownConverter Converter = new();

    // ---- Корректность MarkdownV2 ----

    [Theory]
    [InlineData("Hello. World! (a) [b] #d +e -f =g |h ~i >k _l *m \\ end.")]
    [InlineData("**bold** *italic* __underline__ ~~strike~~ ***bi*** `code` [l](https://x.y/a_(b))")]
    [InlineData("> quote **bold\n> continues**")]
    [InlineData("```csharp\nvar x = a`b \\ c;\n```")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |")]
    [InlineData("1. > «Цитата» — Автор\n2. > «Ещё» — Автор")]
    [InlineData("- > - a")]
    public void Output_IsValidMarkdownV2(string markdown)
    {
        ConversionAssert.Solid(markdown);
        ConversionAssert.Parts(markdown);
    }

    [Theory]
    [MemberData(nameof(HandmadeCases))]
    public void HandmadeCase_IsValidAsWholeAndAsSmallParts(string markdown)
    {
        var solid = ConversionAssert.Solid(markdown);
        foreach (var limit in new[] { ConversionAssert.DefaultLimit, 64, 16 })
        {
            var parts = ConversionAssert.Parts(markdown, limit);
            // Разрезание не теряет и не дублирует видимый текст
            Assert.Equal(ConversionAssert.WithoutWhitespace(solid.Text), ConversionAssert.WithoutWhitespace(ConversionAssert.VisibleText(parts)));
        }
    }

    public static IEnumerable<TheoryDataRow<string>> HandmadeCases()
    {
        return MarkdownSamples.Handmade.Select(static sample => new TheoryDataRow<string>(sample.Markdown)
        {
            TestDisplayName = sample.Name
        });
    }

    // ---- M1: блок длиннее лимита режется ----

    [Theory]
    [InlineData(150)]
    [InlineData(1500)]
    public void Parts_LongCodeBlock_AreSplitByLinesAndKeepLanguage(int lineCount)
    {
        var lines = Enumerable.Range(1, lineCount).Select(static i => string.Create(CultureInfo.InvariantCulture, $"print(\"hello world, this is line {i}\")")).ToArray();
        var markdown = "Вот:\n\n```python\n" + string.Join('\n', lines) + "\n```";

        var results = ConversionAssert.Parts(markdown, ConversionAssert.DefaultLimit, out var parts);

        Assert.True(parts.Length > 1);
        foreach (var part in parts.Skip(1))
        {
            // Каждый кусок кода - снова блок кода с тем же языком
            Assert.StartsWith("```python\n", part, StringComparison.Ordinal);
        }

        var visibleLines = results.SelectMany(static result => result.Text.Split('\n')).Where(static line => line.Length > 0).ToList();
        Assert.Equal(["Вот:", .. lines], visibleLines);
    }

    [Fact]
    public void Parts_LongListAndParagraph_FitIntoLimit()
    {
        var list = string.Concat(Enumerable.Range(1, 80).Select(static i => string.Create(CultureInfo.InvariantCulture, $"{i}. **Пункт {i}** — описание пункта номер {i}, достаточно длинное для теста.\n")));
        var paragraph = string.Concat(Enumerable.Repeat("Слово ", 900));
        foreach (var markdown in new[] { list, paragraph })
        {
            var parts = ConversionAssert.Parts(markdown);
            Assert.True(parts.Count > 1);
        }
    }

    [Fact]
    public void Parts_LongList_AreSplitBetweenItems()
    {
        var items = Enumerable.Range(1, 80).Select(static i => string.Create(CultureInfo.InvariantCulture, $"{i}. Пункт {i} — описание пункта номер {i}, достаточно длинное для теста.")).ToArray();

        var parts = ConversionAssert.Parts(string.Join('\n', items));

        Assert.True(parts.Count > 1);
        var visibleLines = parts.SelectMany(static part => part.Text.Split('\n')).ToList();
        Assert.Equal(items, visibleLines);
    }

    [Fact]
    public void Parts_LongParagraph_AreSplitBetweenWords()
    {
        var parts = ConversionAssert.Parts(string.Concat(Enumerable.Repeat("Слово ", 900)));

        Assert.True(parts.Count > 1);
        var words = parts.SelectMany(static part => part.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal(900, words.Count);
        Assert.All(words, static word => Assert.Equal("Слово", word));
    }

    [Fact]
    public void Parts_LongTextWithoutSpaces_AreSplitBetweenCharacters()
    {
        var parts = ConversionAssert.Parts(new('x', 10_000));

        Assert.True(parts.Count > 1);
        Assert.Equal(new string('x', 10_000), string.Concat(parts.Select(static part => part.Text)));
    }

    [Fact]
    public void Parts_EscapedCharacters_AreNeverCutInsideEscapeSequence()
    {
        // Каждая точка в MarkdownV2 занимает два символа "\.", разрез посередине сломал бы обе части
        var parts = ConversionAssert.Parts(new('.', 5_001));

        Assert.True(parts.Count > 1);
        Assert.Equal(new string('.', 5_001), string.Concat(parts.Select(static part => part.Text)));
    }

    [Fact]
    public void Parts_SurrogatePairsAndGraphemes_AreNeverCut()
    {
        var thumbs = string.Concat(Enumerable.Repeat("👍", 3_001));
        var families = string.Concat(Enumerable.Repeat("👨‍👩‍👧‍👦", 501));

        var thumbParts = ConversionAssert.Parts(thumbs);
        var familyParts = ConversionAssert.Parts(families);

        Assert.True(thumbParts.Count > 1);
        Assert.Equal(thumbs, string.Concat(thumbParts.Select(static part => part.Text)));
        Assert.True(familyParts.Count > 1);
        Assert.All(familyParts, static part => Assert.Equal(0, part.Text.Replace("👨‍👩‍👧‍👦", string.Empty, StringComparison.Ordinal).Length));
    }

    [Fact]
    public void Parts_LongBoldParagraph_ReopenBoldInEveryPart()
    {
        var parts = ConversionAssert.Parts("**" + string.Concat(Enumerable.Repeat("жирный ", 600)).TrimEnd() + "**");

        Assert.True(parts.Count > 1);
        Assert.All(parts, static part => Assert.Contains(part.Entities, entity => entity.Type == TelegramParsedEntityType.Bold && entity.Offset == 0 && entity.Length == part.Text.Length));
    }

    [Fact]
    public void Parts_LongQuote_ContinueQuoteInEveryPart()
    {
        var markdown = string.Join("\n>\n", Enumerable.Range(1, 60).Select(static i => string.Create(CultureInfo.InvariantCulture, $"> Абзац цитаты номер {i}, в нём **жирный** текст и немного слов для длины.")));

        var parts = ConversionAssert.Parts(markdown);

        Assert.True(parts.Count > 1);
        Assert.All(parts, static part => Assert.Contains(part.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote && entity.Offset == 0));
    }

    [Fact]
    public void Parts_LongTable_StayPreformattedInEveryPart()
    {
        var markdown = "| Команда | Описание |\n|---|---|\n" + string.Concat(Enumerable.Range(1, 300).Select(static i => string.Create(CultureInfo.InvariantCulture, $"| `cmd{i}` | описание команды {i} |\n")));

        var parts = ConversionAssert.Parts(markdown);

        Assert.True(parts.Count > 1);
        Assert.All(parts, static part => Assert.Contains(part.Entities, entity => entity.Type == TelegramParsedEntityType.Pre && entity.Length >= part.Text.TrimEnd().Length));
        Assert.Contains("cmd300 | описание команды 300", ConversionAssert.VisibleText(parts), StringComparison.Ordinal);
    }

    [Fact]
    public void Parts_HeadingBeforeOversizedBlock_ShareFirstPart()
    {
        var markdown = "## Заголовок\n\n```\n" + string.Join('\n', Enumerable.Repeat("строка кода", 400)) + "\n```";

        var parts = ConversionAssert.Parts(markdown);

        // Блок, который всё равно придётся резать, начинается сразу после заголовка, а не отдельным сообщением
        Assert.Contains("строка кода", parts[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Parts_BlocksThatFit_AreNotSplit()
    {
        var first = string.Join(' ', Enumerable.Repeat("первый", 200));
        var second = string.Join(' ', Enumerable.Repeat("второй", 200));

        var parts = ConversionAssert.Parts(first + "\n\n" + second);

        Assert.Equal([first, second], parts.Select(static part => part.Text));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(4096)]
    [InlineData(100_000)]
    public void Parts_AnyLimit_IsRespected(int limit)
    {
        var markdown = string.Concat(Enumerable.Repeat(MarkdownSamples.Mixed, 20));

        var parts = ConversionAssert.Parts(markdown, limit);
        var solid = ConversionAssert.Solid(markdown);

        Assert.Equal(ConversionAssert.WithoutWhitespace(solid.Text), ConversionAssert.WithoutWhitespace(ConversionAssert.VisibleText(parts)));
    }

    [Fact]
    public void Parts_HugeInput_IsSplitQuickly()
    {
        var markdown = string.Concat(Enumerable.Repeat(MarkdownSamples.Mixed, 400));
        var stopwatch = Stopwatch.StartNew();

        var parts = ConversionAssert.Parts(markdown);

        stopwatch.Stop();
        Assert.True(markdown.Length > 200_000);
        Assert.True(parts.Count > 100);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), stopwatch.Elapsed.ToString());
    }

    [Fact]
    public void Parts_TooSmallLimit_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(static () => Converter.ConvertToPartedTelegramMarkdown("text", 1));
    }

    [Fact]
    public void Parts_TextWithoutSpacesInAnyScript_AreSplitBetweenCharacters()
    {
        // Китайский текст без пробелов и переводов строк
        var markdown = string.Concat(Enumerable.Repeat("人工智能在软件开发中的应用越来越广泛。", 300));

        var parts = ConversionAssert.Parts(markdown, 500);

        Assert.True(parts.Count > 1);
        Assert.Equal(markdown, string.Concat(parts.Select(static part => part.Text)));
    }

    [Fact]
    public void Parts_LinkLongerThanLimit_FallsBackToPlainText()
    {
        // Сама ссылка с URL не влезает ни в одно сообщение - её текст уходит без форматирования, но не теряется
        var markdown = "Начало [текст ссылки](https://example.com/" + new string('a', 3_000) + ") конец";

        var parts = ConversionAssert.Parts(markdown);

        Assert.Equal("Начало текст ссылки конец", string.Join(' ', parts.Select(static part => part.Text)));
    }

    [Fact]
    public void Parts_CodeWithLineBreakInsideQuote_StaysInQuote()
    {
        var markdown = "> <code>a<br>b</code> c\n> next **line**";

        var result = ConversionAssert.Convert(markdown);

        Assert.Equal("a\nb c\nnext line", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Code, "a\nb");
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote && entity.Offset == 0 && entity.Length >= "a\nb c\nnext line".Length);
    }

    // ---- M2: чек-листы ----

    [Fact]
    public void TaskList_KeepsWholeItemWithFormatting()
    {
        var result = ConversionAssert.Convert("- [x] Установить `dotnet` и **настроить** [SDK](https://dot.net)\n- [ ] **Bold** first");

        Assert.Equal("- [x] Установить dotnet и настроить SDK\n- [ ] Bold first", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Code, "dotnet");
        AssertEntity(result, TelegramParsedEntityType.Bold, "настроить");
        AssertEntity(result, TelegramParsedEntityType.TextUrl, "SDK");
        AssertEntity(result, TelegramParsedEntityType.Bold, "Bold");
    }

    [Theory]
    [InlineData("- [ ] Step 1\n  - sub a\n  - sub b\n- [x] Step 2", "- [ ] Step 1\n  • sub a\n  • sub b\n- [x] Step 2")]
    [InlineData("- top\n  - [x] nested task", "• top\n  - [x] nested task")]
    [InlineData("1. [x] numbered task\n2. [ ] another", "1. [x] numbered task\n2. [ ] another")]
    [InlineData("- [x] first paragraph\n\n  second paragraph", "- [x] first paragraph\n  second paragraph")]
    public void TaskList_KeepsSubItemsAndParagraphs(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    // ---- M3: текст, которому нет соответствия в Telegram, не съедается расширениями ----

    [Theory]
    [InlineData("Привет, {username}! Используйте {key: value}, {0} и f\"{name}\".", "Привет, {username}! Используйте {key: value}, {0} и f\"{name}\".")]
    [InlineData("Формула $\\frac{a}{b}$ и $c_{ij}$", "Формула $\\frac{a}{b}$ и $c_{ij}$")]
    [InlineData("Use std::vector::push_back or std::move и std::forward.", "Use std::vector::push_back or std::move и std::forward.")]
    [InlineData("# std::move и std::forward", "std::move и std::forward")]
    [InlineData(":::note\nInside container\n:::", ":::note\nInside container\n:::")]
    [InlineData("a) first\nb) second", "a) first\nb) second")]
    [InlineData("Some text\nJ. K. Rowling wrote it", "Some text\nJ. K. Rowling wrote it")]
    [InlineData("Term\n: Definition of the term", "Term\n: Definition of the term")]
    [InlineData("# Title {#custom-id}\n\nPara {.cls}", "Title {#custom-id}\n\nPara {.cls}")]
    [InlineData("**bold**{.c} and `code`{#id}", "bold{.c} and code{#id}")]
    public void TextWithoutTelegramEquivalent_IsKeptAsWritten(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Fact]
    public void Alert_KeepsItsKindAsQuoteTitle()
    {
        var result = ConversionAssert.Convert("> [!WARNING]\n> Не удаляйте базу.");

        Assert.Equal("Warning\nНе удаляйте базу.", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, "Warning");
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote);
    }

    // ---- M4: спойлеры ----

    [Fact]
    public void Spoiler_IsParsedWithNestedFormatting()
    {
        var result = ConversionAssert.Convert("Ответ: ||42||, а ещё ||**жирный** секрет||");

        Assert.Equal("Ответ: 42, а ещё жирный секрет", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Spoiler, "42");
        AssertEntity(result, TelegramParsedEntityType.Spoiler, "жирный секрет");
        AssertEntity(result, TelegramParsedEntityType.Bold, "жирный");
    }

    [Fact]
    public void Spoiler_WorksInHeadingAndQuote()
    {
        var result = ConversionAssert.Convert("## Финал: ||все умерли||\n\n> Цитата ||с секретом||");

        AssertEntity(result, TelegramParsedEntityType.Spoiler, "все умерли");
        AssertEntity(result, TelegramParsedEntityType.Spoiler, "с секретом");
    }

    [Theory]
    [InlineData("if a || b then c || d")]
    [InlineData("a||b||c")]
    [InlineData("|| spaced ||")]
    [InlineData("x ||y")]
    [InlineData("`a || b` and a | b")]
    public void DoublePipeWithoutSpoilerSyntax_StaysText(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(markdown.Replace("`", string.Empty, StringComparison.Ordinal), result.Text);
        Assert.DoesNotContain(result.Entities, static entity => entity.Type == TelegramParsedEntityType.Spoiler);
    }

    [Fact]
    public void Table_DoublePipesAreEmptyCellsNotSpoilers()
    {
        const string markdown = """
                                | JOIN | Левая | Правая |
                                |---|---|---|
                                | INNER | только совпадения ||
                                | LEFT | все | NULL |
                                | RIGHT | NULL | все |
                                | FULL | все | все |
                                | CROSS | декартово произведение ||
                                """;

        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(
            "JOIN | Левая | Правая\nINNER | только совпадения |\nLEFT | все | NULL\nRIGHT | NULL | все\nFULL | все | все\nCROSS | декартово произведение |",
            result.Text);
        Assert.DoesNotContain(result.Entities, static entity => entity.Type == TelegramParsedEntityType.Spoiler);
    }

    [Fact]
    public void Table_SpoilerSyntaxInsideCellIsNotParsed()
    {
        var result = ConversionAssert.Convert("| a | b |\n|---|---|\n| x ||y|| z | w |");

        Assert.DoesNotContain(result.Entities, static entity => entity.Type == TelegramParsedEntityType.Spoiler);
        Assert.Contains("y", result.Text, StringComparison.Ordinal);
        Assert.Contains("w", result.Text, StringComparison.Ordinal);
    }

    // ---- M5: вложенные списки ----

    [Fact]
    public void NestedList_KeepsCodeBlock()
    {
        var result = ConversionAssert.Convert("1. **Backend**\n   - Install deps:\n     ```bash\n     pip install fastapi\n     ```\n   - Run it\n2. Frontend");

        Assert.Equal("1. Backend\n  • Install deps:\npip install fastapi\n  • Run it\n2. Frontend", result.Text);
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.PreCode && entity.Argument == "bash");
    }

    [Theory]
    [InlineData("1. First para.\n\n   Second para.\n2. Next", "1. First para.\n  Second para.\n2. Next")]
    [InlineData("- item\n  - nested\n\n  continuation para\n- next", "• item\n  • nested\n  continuation para\n• next")]
    [InlineData("- a\n  - b\n    - c\n- d", "• a\n  • b\n    • c\n• d")]
    [InlineData("- top\n  - nested first para\n\n    nested second para\n- end", "• top\n  • nested first para\n    nested second para\n• end")]
    [InlineData("- top\n  - nested\n\n    ### Heading\n- end", "• top\n  • nested\n    Heading\n• end")]
    public void ListBlocks_AreSeparatedAndIndented(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    // ---- Номера пунктов: как в исходнике ----

    [Theory]
    [InlineData("1969. Вудсток\n1991. Linux\n2007. iPhone", "1969. Вудсток\n1991. Linux\n2007. iPhone")]
    [InlineData("5. пять\n4. четыре\n3. три\n2. два\n1. один", "5. пять\n4. четыре\n3. три\n2. два\n1. один")]
    [InlineData("1. one\n2. two\n2. two again\n10. ten", "1. one\n2. two\n2. two again\n10. ten")]
    [InlineData("5. five\n6. six", "5. five\n6. six")]
    [InlineData("0. zero\n1. one", "0. zero\n1. one")]
    [InlineData("007. bond\n8. next", "7. bond\n8. next")]
    [InlineData("1. top\n\n   10. ten\n   20. twenty\n2. next", "1. top\n  10. ten\n  20. twenty\n2. next")]
    [InlineData("> 3. a\n> 2. b\n> 1. c", "3. a\n2. b\n1. c")]
    public void OrderedList_KeepsNumbersFromSource(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Theory]
    [InlineData("1. one\n1. two\n1. three", "1. one\n2. two\n3. three")]
    [InlineData("3. a\n3. b\n3. c", "3. a\n4. b\n5. c")]
    [InlineData("1. top\n   1. a\n   1. b\n1. next", "1. top\n  1. a\n  2. b\n2. next")]
    public void OrderedList_WithOneNumberForAllItems_IsNumberedConsecutively(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Fact]
    public void NestedList_KeepsQuoteAndTable()
    {
        var result = ConversionAssert.Convert("- top\n  - nested\n\n    > quoted text\n\n    | a | b |\n    |---|---|\n    | 1 | 2 |\n- end");

        Assert.Equal("• top\n  • nested\nquoted text\na | b\n1 | 2\n• end", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Pre, "a | b\n1 | 2");
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote);
    }

    // ---- M6: HTML-сущности ----

    [Theory]
    [InlineData("A &amp; B &lt;T&gt; &copy;", "A & B <T> ©")]
    [InlineData("x&nbsp;y", "x y")]
    [InlineData("a &#8212; b &#x41;", "a — b A")]
    [InlineData("&quot;q&quot;", "\"q\"")]
    [InlineData("| a |\n|---|\n| x &amp; y |", "a\nx & y")]
    public void HtmlEntities_AreDecoded(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    // ---- M8: HTML ----

    [Fact]
    public void InlineHtmlTags_BecomeFormatting()
    {
        var result = ConversionAssert.Convert("Text <b>bold</b>, <i>it</i>, <u>u</u>, <code>a.b</code>, <s>s</s>, <a href=\"https://x.y/a_b\">link</a>, <span class=\"tg-spoiler\">sp</span>");

        Assert.Equal("Text bold, it, u, a.b, s, link, sp", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, "bold");
        AssertEntity(result, TelegramParsedEntityType.Italic, "it");
        AssertEntity(result, TelegramParsedEntityType.Underline, "u");
        AssertEntity(result, TelegramParsedEntityType.Code, "a.b");
        AssertEntity(result, TelegramParsedEntityType.Strikethrough, "s");
        AssertEntity(result, TelegramParsedEntityType.TextUrl, "link");
        AssertEntity(result, TelegramParsedEntityType.Spoiler, "sp");
    }

    [Theory]
    [InlineData("line one<br>line two<br/>line three", "line one\nline two\nline three")]
    [InlineData("<div>\n<b>Bold</b> and 1.5 * 2 &amp; <i>x</i>\n</div>", "Bold and 1.5 * 2 & x")]
    [InlineData("<think>\nreasoning here\n</think>\n\nAnswer.", "reasoning here\n\nAnswer.")]
    [InlineData("<ul>\n<li>one</li>\n<li>two</li>\n</ul>", "• one\n• two")]
    [InlineData("text <!-- hidden --> more", "text  more")]
    public void Html_KeepsTextAndLineBreaks(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Fact]
    public void HtmlBlock_FormattingMarkersAreNotEscaped()
    {
        var result = ConversionAssert.Convert("<div>\n<b>Bold</b> and 1.5 * 2 &amp; <i>x</i>\n</div>");

        AssertEntity(result, TelegramParsedEntityType.Bold, "Bold");
        AssertEntity(result, TelegramParsedEntityType.Italic, "x");
    }

    [Theory]
    [InlineData("<b>unclosed bold and more", "unclosed bold and more")]
    [InlineData("text</b> with only closing tag", "text with only closing tag")]
    [InlineData("<b>a <i>b</b> c</i>", "a b c")]
    [InlineData("*a <b>b* c</b>", "a b c")]
    [InlineData("<code>a <b>b</b></code>", "a b")]
    [InlineData("<div>\n<b>x <i>y\n</div>", "x y")]
    public void UnpairedOrMisnestedHtmlTags_StayValid(string markdown, string expected)
    {
        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(expected, result.Text);
        ConversionAssert.Parts(markdown, 16);
    }

    // ---- Незнакомый тег - это текст ----

    [Theory]
    [InlineData("Используйте Task<T>, а не List<int>.", "Используйте Task<T>, а не List<int>.")]
    [InlineData("Нажмите <Enter>, потом <Ctrl>+<C>.", "Нажмите <Enter>, потом <Ctrl>+<C>.")]
    [InlineData("kubectl logs <pod-name> -n <namespace>", "kubectl logs <pod-name> -n <namespace>")]
    [InlineData("Добавьте <input type=\"text\" name=\"q\"> в </form>", "Добавьте <input type=\"text\" name=\"q\"> в </form>")]
    [InlineData("**Option<T>** и *Result<T, E>*", "Option<T> и Result<T, E>")]
    [InlineData("<b>Task<int></b> &amp; <K extends keyof T>", "Task<int> & <K extends keyof T>")]
    public void UnknownHtmlTag_IsShownAsWritten(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Theory]
    [InlineData("Откройте файл:\n\n<filename>\nи найдите строку\nс настройками", "Откройте файл:\n\n<filename>\nи найдите строку\nс настройками")]
    [InlineData("<T>\n\nтекст", "<T>\n\nтекст")]
    [InlineData("</Enter>\nстрока\nещё строка", "</Enter>\nстрока\nещё строка")]
    [InlineData("</script>\nстрока\nещё строка", "</script>\nстрока\nещё строка")]
    public void LineWithUnknownTag_DoesNotStartHtmlBlock(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Theory]
    [InlineData("<style>\n#header { color: red; }\n.x_y { margin: 0; }\n</style>", "<style>\n#header { color: red; }\n.x_y { margin: 0; }\n</style>")]
    [InlineData("<script>\nif (a < b && c > d) { alert(\"*x*\"); }\n</script>", "<script>\nif (a < b && c > d) { alert(\"*x*\"); }\n</script>")]
    [InlineData("Поле:\n<textarea rows=\"2\">\n**не жирный**\n</textarea>", "<textarea rows=\"2\">\n**не жирный**\n</textarea>")]
    [InlineData("  <style>\n  #a { }\n  #b { }\n  </style>", "<style>\n  #a { }\n  #b { }\n  </style>")]
    public void ScriptStyleOrTextareaBlock_IsShownAsWrittenInCodeBlock(string markdown, string block)
    {
        var result = ConversionAssert.Convert(markdown);

        // Внутри код, а не Markdown: ни заголовков из #, ни курсива из *x*, ни склеенных строк
        AssertEntity(result, TelegramParsedEntityType.Pre, block);
    }

    [Fact]
    public void ScriptOrStyleTagWithoutClosingTag_DoesNotSwallowTheRest()
    {
        // Без </style> блок тянулся бы до конца ответа: тег здесь - просто слово в тексте
        var result = ConversionAssert.Convert("<style> задаёт стили страницы,\n<script> подключает скрипт.\n\n**Итог:** оба тега живут в <head>.");

        Assert.Equal("<style> задаёт стили страницы,\n<script> подключает скрипт.\n\nИтог: оба тега живут в <head>.", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, "Итог:");
        Assert.DoesNotContain(result.Entities, static entity => entity.Type is TelegramParsedEntityType.Pre or TelegramParsedEntityType.PreCode);
    }

    [Fact]
    public void LineWithUnknownTag_KeepsMarkdownBelow()
    {
        var result = ConversionAssert.Convert("<Enter>\n**жирный**\n_курсив_");

        Assert.Equal("<Enter>\nжирный\nкурсив", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, "жирный");
        AssertEntity(result, TelegramParsedEntityType.Italic, "курсив");
    }

    [Theory]
    [InlineData("<div>\nUse List<int> here\n</div>", "Use List<int> here")]
    [InlineData("<p>Press <kbd>Ctrl</kbd> + <Enter></p>", "Press Ctrl + <Enter>")]
    [InlineData("| Тип | Пример |\n|---|---|\n| Task<T> | List<int> и <br> <b>b</b> |", "Тип | Пример\nTask<T> | List<int> и   b")]
    public void UnknownHtmlTag_IsTextInsideHtmlAndTables(string markdown, string expected)
    {
        Assert.Equal(expected, ConversionAssert.Convert(markdown).Text);
    }

    [Fact]
    public void HtmlBlock_ManyUnclosedTags_IsLinear()
    {
        var markdown = "<div>\n" + string.Concat(Enumerable.Repeat("<b>x ", 20_000)) + "\n</div>";
        var stopwatch = Stopwatch.StartNew();

        var parts = ConversionAssert.Parts(markdown);

        stopwatch.Stop();
        Assert.NotEmpty(parts);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), stopwatch.Elapsed.ToString());
    }

    // ---- M9: пункт списка, начинающийся с цитаты ----

    [Theory]
    [InlineData("1. > «Цитата один» — Автор\n2. > «Цитата два» — Автор", "1.\n«Цитата один» — Автор\n2.\n«Цитата два» — Автор")]
    [InlineData("- > quoted\n- next", "•\nquoted\n• next")]
    [InlineData("- > - a", "•\n• a")]
    public void ListItemStartingWithQuote_StartsQuoteOnNewLine(string markdown, string expected)
    {
        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(expected, result.Text);
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote);
    }

    // ---- M10: код и таблица внутри цитаты ----

    [Fact]
    public void QuoteWithCode_KeepsCodeIntact()
    {
        var result = ConversionAssert.Convert("> text\n>\n> ```python\n> print(1)\n>\n> print(2)\n> ```\n>\n> after");

        // Ни '>' внутри кода, ни потерянных пустых строк
        AssertEntity(result, TelegramParsedEntityType.PreCode, "print(1)\n\nprint(2)");
        Assert.Equal("text\n\nprint(1)\n\nprint(2)\n\nafter", result.Text);
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote && entity.Offset == 0 && entity.Length >= "text\n\nprint(1)\n\nprint(2)\n\nafter".Length);
    }

    [Fact]
    public void QuoteWithTable_KeepsTableIntact()
    {
        var result = ConversionAssert.Convert("> | a | b |\n> |---|---|\n> | 1 | 2 |");

        AssertEntity(result, TelegramParsedEntityType.Pre, "a | b\n1 | 2");
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.BlockQuote);
    }

    // ---- M12: жирный в заголовке, курсив без невидимых символов ----

    [Theory]
    [InlineData("## **Bold title**", "Bold title")]
    [InlineData("### Шаг 1: **Установка** пакетов", "Шаг 1: Установка пакетов")]
    [InlineData("# Title with `code` and [link](https://x.y/a_b)", "Title with code and link")]
    public void Heading_IsBoldAsAWhole(string markdown, string expected)
    {
        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(expected, result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, expected);
    }

    [Theory]
    [InlineData("*italic* and _italic_", "italic and italic")]
    [InlineData("***bold italic***", "bold italic")]
    [InlineData("___text___ and __*a*__ and *__b__*", "text and a and b")]
    [InlineData("_a_ _b_ _c_", "a b c")]
    [InlineData("<i>html</i><u>tags</u>", "htmltags")]
    public void Italic_AddsNoInvisibleCharacters(string markdown, string expected)
    {
        var output = Converter.ConvertToSolidTelegramMarkdown(markdown);
        var result = ConversionAssert.Convert(markdown);

        Assert.DoesNotContain("​", output, StringComparison.Ordinal);
        Assert.Equal(expected, result.Text);
        Assert.Contains(result.Entities, static entity => entity.Type == TelegramParsedEntityType.Italic);
    }

    // ---- Код внутри ссылки и спойлера: ссылка и спойлер остаются ----

    [Theory]
    [InlineData("[`src/x.cs`](https://example.com/src/x.cs)", "src/x.cs")]
    [InlineData("См. [файл `y.cs`](https://example.com/y) рядом", "файл y.cs")]
    [InlineData("**[`z.cs`](https://example.com/z)**", "z.cs")]
    [InlineData("<a href=\"https://example.com/h\"><code>h.cs</code></a>", "h.cs")]
    public void CodeInsideLink_KeepsLink(string markdown, string linkText)
    {
        var result = ConversionAssert.Convert(markdown);

        // Так сущности увидит получатель: код поверх всей ссылки Telegram оставил бы вместо неё
        var shown = TelegramSentEntities.Fix(result.Entities);
        Assert.Contains(shown, entity => entity.Type == TelegramParsedEntityType.TextUrl && result.Text.Substring(entity.Offset, entity.Length) == linkText);
    }

    [Theory]
    [InlineData("Ответ: ||`42`||", "42")]
    [InlineData("||ответ `43` тут||", "ответ 43 тут")]
    [InlineData("||**`44`**||", "44")]
    [InlineData("<tg-spoiler><code>45</code></tg-spoiler>", "45")]
    [InlineData("<tg-spoiler><pre>46\n47</pre></tg-spoiler>", "46\n47")]
    public void CodeInsideSpoiler_StaysHidden(string markdown, string hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        var result = ConversionAssert.Convert(markdown);

        // Код не может быть частью спойлера: Telegram снял бы спойлер со всего, что было кодом
        var shown = TelegramSentEntities.Fix(result.Entities);
        var start = result.Text.IndexOf(hidden, StringComparison.Ordinal);
        Assert.True(start >= 0, result.Text);
        for (var i = start; i < start + hidden.Length; i++)
        {
            var position = i;
            Assert.True(
                char.IsWhiteSpace(result.Text[position]) || shown.Any(entity => entity.Type == TelegramParsedEntityType.Spoiler && entity.Offset <= position && position < entity.Offset + entity.Length),
                $"Символ «{result.Text[position]}» на позиции {position} не под спойлером: «{result.Text}»");
        }
    }

    // ---- Не больше 100 сущностей в части ----

    [Fact]
    public void Parts_ManyInlineCodes_AreSplitBeforeTelegramDropsEntities()
    {
        var codes = Enumerable.Range(1, 250).Select(static i => string.Create(CultureInfo.InvariantCulture, $"c{i}")).ToArray();
        var markdown = "Команды: " + string.Join(", ", codes.Select(static code => "`" + code + "`")) + ".";

        // Каждая часть проверяется в ConversionAssert: не больше 100 сущностей так, как их отправит tdlib
        var parts = ConversionAssert.Parts(markdown);

        Assert.True(parts.Count >= 3);
        var shownCodes = parts.SelectMany(static part => part.Entities.Where(static entity => entity.Type == TelegramParsedEntityType.Code).Select(entity => part.Text.Substring(entity.Offset, entity.Length)));
        Assert.Equal(codes, shownCodes);
        // Режется по лимиту сущностей, а не намного раньше
        Assert.True(TelegramSentEntities.Count(parts[0].Entities) > 90);
    }

    [Fact]
    public void Parts_ListWithManyLinks_KeepEveryLink()
    {
        // Три сущности на короткий пункт: по длине в часть влезло бы около 60 пунктов, по числу сущностей - 33
        var markdown = string.Join('\n', Enumerable.Range(1, 150).Select(static i => string.Create(CultureInfo.InvariantCulture, $"- **П{i}:** [д{i}](https://e.x/{i}) и `k{i}`")));

        var parts = ConversionAssert.Parts(markdown);

        Assert.True(parts.Count >= 5);
        var links = parts.SelectMany(static part => part.Entities.Where(static entity => entity.Type == TelegramParsedEntityType.TextUrl)).Select(static entity => entity.Argument).ToList();
        Assert.Equal(Enumerable.Range(1, 150).Select(static i => string.Create(CultureInfo.InvariantCulture, $"https://e.x/{i}")), links);
        // Части режутся между пунктами
        Assert.All(parts, static part => Assert.StartsWith("• П", part.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void Parts_NestedStyles_AreCountedAsTelegramSplitsThem()
    {
        // Курсив внутри жирного: tdlib режет жирный на два куска, сущностей уходит больше, чем написано
        var markdown = string.Join(' ', Enumerable.Range(1, 150).Select(static i => string.Create(CultureInfo.InvariantCulture, $"**жирный _курсив {i}_ ещё**")));

        var parts = ConversionAssert.Parts(markdown);

        Assert.True(parts.Count > 1);
        Assert.Equal(150, parts.Sum(static part => part.Entities.Count(static entity => entity.Type == TelegramParsedEntityType.Italic)));
    }

    // ---- Ссылка в таблице не теряет адрес ----

    [Theory]
    [InlineData("| Файл |\n|---|\n| [README.md](https://example.com/README.md) |", "Файл\nREADME.md (https://example.com/README.md)")]
    [InlineData("| Файл |\n|---|\n| [`src/x.cs`](https://example.com/x) |", "Файл\nsrc/x.cs (https://example.com/x)")]
    [InlineData("| a |\n|---|\n| [https://x.y](https://x.y) |", "a\nhttps://x.y")]
    [InlineData("| a |\n|---|\n| [](https://x.y/empty) |", "a\nhttps://x.y/empty")]
    [InlineData("| a |\n|---|\n| ![logo](https://x.y/l.png) |", "a\nlogo (https://x.y/l.png)")]
    [InlineData("| a |\n|---|\n| [docs][d] |\n\n[d]: https://x.y/docs", "a\ndocs (https://x.y/docs)")]
    public void Table_LinkKeepsAddressAsText(string markdown, string expected)
    {
        var result = ConversionAssert.Convert(markdown);

        Assert.Equal(expected, result.Text);
        AssertEntity(result, TelegramParsedEntityType.Pre, expected);
    }

    // ---- Неизвестное выделение показывается как написано ----

    [Fact]
    public void UnknownEmphasis_KeepsDelimitersAndContent()
    {
        // В конвейере конвертера таких выделений нет (они ничему не соответствуют в Telegram), поэтому рендерер
        // вызывается напрямую с документом, разобранным конвейером с ^sup^, ==mark== и ++ins++
        var pipeline = new MarkdownPipelineBuilder()
            .UseEmphasisExtras(EmphasisExtraOptions.Superscript | EmphasisExtraOptions.Marked | EmphasisExtraOptions.Inserted)
            .Build();
        var document = Markdig.Markdown.Parse("x^2^, ==marked **bold**== and ++inserted++", pipeline);
        var assembly = typeof(DefaultTelegramMarkdownConverter).Assembly;
        var renderer = assembly.GetType("TgLlmBot.Services.Telegram.Markdown.Internal.TelegramMarkdownRenderer", true)!;
        var serializer = assembly.GetType("TgLlmBot.Services.Telegram.Markdown.Internal.Formatting.MarkdownV2Serializer", true)!;
        var formatted = renderer.GetMethod("Render")!.Invoke(null, [document])!;
        var output = (string) serializer.GetMethod("Serialize", [formatted.GetType()])!.Invoke(null, [formatted])!;

        var result = TelegramMarkdownV2.Parse(output);

        Assert.True(result.Ok, result.Error);
        Assert.Equal("x^2^, ==marked bold== and ++inserted++", result.Text);
        AssertEntity(result, TelegramParsedEntityType.Bold, "bold");
    }

    private static void AssertEntity(TelegramParseResult result, TelegramParsedEntityType type, string text)
    {
        var found = result.Entities.Any(entity => entity.Type == type && string.Equals(result.Text.Substring(entity.Offset, entity.Length), text, StringComparison.Ordinal));
        var entities = string.Join(", ", result.Entities.Select(entity => string.Create(CultureInfo.InvariantCulture, $"{entity.Type}@{entity.Offset}+{entity.Length}")));
        Assert.True(found, $"Нет сущности {type} над «{text}». Текст: «{result.Text}», сущности: {entities}");
    }
}

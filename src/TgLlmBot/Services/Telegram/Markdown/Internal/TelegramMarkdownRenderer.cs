using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;
using TgLlmBot.Services.Telegram.Markdown.Internal.Html;

namespace TgLlmBot.Services.Telegram.Markdown.Internal;

/// <summary>
///     Превращает документ Markdig в <see cref="FormattedText" /> - видимый текст с сущностями Telegram.
///     Синтаксис MarkdownV2 и экранирование здесь не нужны: ими занимается <see cref="MarkdownV2Serializer" />.
/// </summary>
/// <remarks>
///     Как отображается то, чего в Telegram нет:
///     <list type="bullet">
///         <item>заголовок - жирным абзацем;</item>
///         <item>список - строками с маркером (<c>•</c>, номер из исходника, <c>- [x]</c> для чек-листа), вложенный - с отступом;</item>
///         <item>таблица - блоком кода, ячейки через <c>|</c>;</item>
///         <item>горизонтальная линия - <c>---</c>;</item>
///         <item>картинка - ссылкой с альтернативным текстом;</item>
///         <item>
///             HTML - теги форматирования превращаются в сущности, остальные известные теги (<see cref="HtmlTagNames" />)
///             отбрасываются, текст остаётся; незнакомый тег (<c>List&lt;int&gt;</c>, <c>&lt;Enter&gt;</c>) - это текст.
///         </item>
///     </list>
/// </remarks>
internal sealed class TelegramMarkdownRenderer
{
    private const string BulletMarker = "•";
    private const string ContinuationIndent = "  ";
    private const string ThematicBreakText = "---";
    private const int MaxBreakPriority = 999;
    private const int MaxLanguageLength = 32;
    private const string PreHtmlTag = "pre";

    private readonly FormattedTextBuilder _builder = new();
    private readonly List<(string Name, EntityHandle Handle)> _openHtmlTags = [];
    private bool _htmlSpacePending;

    /// <summary>
    ///     Сколько тегов <c>&lt;pre&gt;</c> среди <see cref="_openHtmlTags" />.
    /// </summary>
    private int _openHtmlPreCount;

    private TelegramMarkdownRenderer()
    {
    }

    /// <summary>
    ///     Отрисовывает документ.
    /// </summary>
    public static FormattedText Render(MarkdownDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var renderer = new TelegramMarkdownRenderer();
        renderer.RenderBlocks(document, 0, 2);
        return renderer._builder.Build();
    }

    private static int NextPriority(int priority)
    {
        return Math.Min(priority + 1, MaxBreakPriority);
    }

    /// <summary>
    ///     Отрисовывает дочерние блоки, разделяя их <paramref name="newLinesBetween" /> переводами строки.
    /// </summary>
    private void RenderBlocks(ContainerBlock container, int priority, int newLinesBetween)
    {
        var first = true;
        foreach (var block in container)
        {
            if (!first)
            {
                _builder.RequestNewLines(newLinesBetween);
            }

            _builder.RequestBreak(priority);
            var before = _builder.Length;
            RenderBlock(block, priority);
            if (_builder.Length != before)
            {
                first = false;
            }
        }
    }

    private void RenderBlock(Block block, int priority)
    {
        switch (block)
        {
            case HeadingBlock heading:
                RenderHeading(heading);
                break;
            case ParagraphBlock paragraph:
                RenderLeafInlines(paragraph);
                break;
            case ListBlock list:
                RenderList(list, priority);
                break;
            case QuoteBlock quote:
                RenderQuote(quote, priority);
                break;
            case CodeBlock code:
                RenderCode(code);
                break;
            case Table table:
                RenderTable(table);
                break;
            case ThematicBreakBlock:
                _builder.Append(ThematicBreakText);
                break;
            case HtmlBlock html:
                RenderHtmlBlock(html);
                break;
            case LinkReferenceDefinitionGroup:
            case LinkReferenceDefinition:
                // Определения ссылок невидимы: их URL уже подставлены в сами ссылки
                break;
            case ContainerBlock container:
                RenderBlocks(container, NextPriority(priority), 2);
                break;
            case LeafBlock leaf:
                RenderUnknownLeaf(leaf);
                break;
        }
    }

    private void RenderHeading(HeadingBlock heading)
    {
        // В Telegram нет заголовков - делаем абзац жирным. Жирное внутри заголовка так и остаётся жирным
        var bold = _builder.Open(TelegramEntityType.Bold);
        RenderInlines(heading.Inline);
        CloseHtmlTags();
        _builder.Close(bold);
    }

    private void RenderLeafInlines(LeafBlock leaf)
    {
        RenderInlines(leaf.Inline);
        CloseHtmlTags();
    }

    private void RenderUnknownLeaf(LeafBlock leaf)
    {
        if (leaf.Inline is not null)
        {
            RenderLeafInlines(leaf);
        }
        else if (leaf.Lines.Count > 0)
        {
            _builder.Append(leaf.Lines.ToString());
        }
    }

    /// <summary>
    ///     Список. Номер пункта нумерованного списка - тот, что написан в исходнике (<c>1969.</c>, <c>1991.</c>,
    ///     <c>2007.</c> или обратный отсчёт <c>5.</c>, <c>4.</c>, <c>3.</c> остаются как есть). Подряд перенумеровывается
    ///     только «ленивый» список, где у всех пунктов один и тот же номер (<c>1.</c>, <c>1.</c>, <c>1.</c> - 1, 2, 3):
    ///     так его показал бы любой рендерер Markdown.
    /// </summary>
    private void RenderList(ListBlock list, int priority)
    {
        var itemPriority = NextPriority(priority);
        var renumber = list.IsOrdered && HasLazyNumbering(list);
        int? number = null;
        foreach (var block in list)
        {
            if (block is not ListItemBlock item)
            {
                continue;
            }

            if (list.IsOrdered)
            {
                number = renumber && number is { } previous ? previous + 1 : item.Order;
            }

            _builder.RequestNewLines(1);
            _builder.RequestBreak(itemPriority);
            RenderListItem(item, number, itemPriority);
        }
    }

    /// <summary>
    ///     Все пункты (а их больше одного) пронумерованы одним и тем же числом.
    /// </summary>
    private static bool HasLazyNumbering(ListBlock list)
    {
        int? first = null;
        var count = 0;
        foreach (var block in list)
        {
            if (block is not ListItemBlock item)
            {
                continue;
            }

            first ??= item.Order;
            if (item.Order != first)
            {
                return false;
            }

            count++;
        }

        return count > 1;
    }

    /// <summary>
    ///     Пункт списка: маркер, первый абзац на той же строке, остальные блоки (абзацы, вложенные списки, код, цитаты,
    ///     таблицы) - каждый с новой строки. Строки внутри пункта получают отступ, вложенный список - ещё один.
    /// </summary>
    private void RenderListItem(ListItemBlock item, int? number, int priority)
    {
        var task = FindLeadingTaskList(item);
        string marker;
        if (number is { } value)
        {
            marker = value.ToString(CultureInfo.InvariantCulture) + ".";
        }
        else
        {
            marker = task is not null ? "-" : BulletMarker;
        }

        if (task is not null)
        {
            marker += task.Checked ? " [x]" : " [ ]";
        }

        _builder.Append(marker);
        var indent = _builder.Indent;
        _builder.Indent = indent + ContinuationIndent;
        var childPriority = NextPriority(priority);
        var first = true;
        foreach (var block in item)
        {
            if (first && block is ParagraphBlock or HeadingBlock)
            {
                _builder.Append(' ');
                if (task is not null && block is ParagraphBlock paragraph)
                {
                    RenderTaskParagraph(paragraph, task);
                }
                else
                {
                    RenderBlock(block, childPriority);
                }
            }
            else
            {
                // Цитата и блок кода не могут продолжать строку с маркером: Telegram ждёт '>' и ``` в начале строки
                _builder.RequestNewLines(1);
                _builder.RequestBreak(childPriority);
                RenderBlock(block, childPriority);
            }

            first = false;
        }

        _builder.Indent = indent;
    }

    /// <summary>
    ///     Чекбокс в начале пункта списка (<c>- [x] текст</c>) или <see langword="null" />.
    /// </summary>
    private static TaskList? FindLeadingTaskList(ListItemBlock item)
    {
        if (item.Count == 0 || item[0] is not ParagraphBlock paragraph)
        {
            return null;
        }

        return paragraph.Inline?.FirstChild as TaskList;
    }

    private void RenderTaskParagraph(ParagraphBlock paragraph, TaskList task)
    {
        _builder.SkipLeadingSpaces();
        for (var inline = paragraph.Inline?.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            if (!ReferenceEquals(inline, task))
            {
                RenderInline(inline);
            }
        }

        CloseHtmlTags();
    }

    private void RenderQuote(QuoteBlock quote, int priority)
    {
        var handle = _builder.Open(TelegramEntityType.Blockquote);
        var indent = _builder.Indent;
        _builder.Indent = string.Empty;
        if (quote is AlertBlock alert)
        {
            // [!NOTE] и подобные: Markdig убирает метку из текста, возвращаем её заголовком цитаты
            var kind = alert.Kind.ToString();
            if (kind.Length > 0)
            {
                var bold = _builder.Open(TelegramEntityType.Bold);
                _builder.Append(char.ToUpperInvariant(kind[0]) + kind[1..].ToLowerInvariant());
                _builder.Close(bold);
                _builder.RequestNewLines(1);
            }
        }

        RenderBlocks(quote, NextPriority(priority), 2);
        _builder.Indent = indent;
        _builder.Close(handle);
    }

    private void RenderCode(CodeBlock code)
    {
        var content = GetCodeText(code);
        if (content.Length == 0)
        {
            return;
        }

        var language = code is FencedCodeBlock fenced ? SanitizeLanguage(fenced.Info) : null;
        var handle = _builder.Open(TelegramEntityType.Pre, language);
        _builder.Append(content);
        _builder.Close(handle);
    }

    private void RenderTable(Table table)
    {
        // Таблиц в Telegram нет: показываем моноширинным блоком, ячейки через " | ". Спойлеры в ячейках не разбираются
        var content = new StringBuilder();
        foreach (var rowBlock in table)
        {
            if (rowBlock is not TableRow row)
            {
                continue;
            }

            var line = new StringBuilder();
            var firstCell = true;
            foreach (var cellBlock in row)
            {
                if (cellBlock is not TableCell cell)
                {
                    continue;
                }

                if (!firstCell)
                {
                    line.Append(" | ");
                }

                var cellText = new StringBuilder();
                AppendBlockPlainText(cellText, cell);
                line.Append(cellText.Replace('\n', ' '));
                firstCell = false;
            }

            if (content.Length > 0)
            {
                content.Append('\n');
            }

            content.Append(line.ToString().TrimEnd());
        }

        var text = content.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var handle = _builder.Open(TelegramEntityType.Pre);
        _builder.Append(text);
        _builder.Close(handle);
    }

    private void RenderHtmlBlock(HtmlBlock html)
    {
        if (html.Lines.Count > 0)
        {
            var raw = html.Lines.ToString();
            var code = raw.AsSpan().Trim();
            if (html.Type == HtmlBlockType.ScriptPreOrStyle && HtmlTagParser.ReadTagName(code) is { } name && HtmlTagNames.IsRawText(name))
            {
                // <script>, <style>, <textarea> вне блока кода: внутри код, а не HTML и не Markdown - показываем как написано
                // (без отступа перед первым тегом: до трёх пробелов перед блоком Markdown разрешает и не считает текстом)
                var handle = _builder.Open(TelegramEntityType.Pre);
                _builder.Append(code);
                _builder.Close(handle);
            }
            else
            {
                RenderHtml(raw);
            }
        }

        CloseHtmlTags();
    }

    private void RenderInlines(ContainerInline? container)
    {
        if (container is null)
        {
            return;
        }

        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            RenderInline(inline);
        }
    }

    private void RenderInline(Inline inline)
    {
        switch (inline)
        {
            case LiteralInline literal:
                _builder.Append(literal.Content.AsSpan());
                break;
            case HtmlEntityInline entity:
                // &amp; &lt; &nbsp; &copy; &#8212; - уже раскодированы Markdig
                _builder.Append(entity.Transcoded.AsSpan());
                break;
            case CodeInline code:
                RenderInlineCode(code.Content);
                break;
            case LineBreakInline:
                _builder.Append('\n');
                break;
            case EmphasisInline emphasis:
                RenderEmphasis(emphasis);
                break;
            case LinkInline link:
                RenderLink(link);
                break;
            case AutolinkInline autolink:
                RenderAutolink(autolink);
                break;
            case HtmlInline html:
                RenderHtmlInline(html.Tag);
                break;
            case TaskList task:
                _builder.Append(task.Checked ? "[x]" : "[ ]");
                break;
            case ContainerInline container:
                RenderInlines(container);
                break;
        }
    }

    private void RenderInlineCode(string content)
    {
        if (content.Length == 0)
        {
            return;
        }

        var handle = _builder.Open(TelegramEntityType.Code);
        _builder.Append(content);
        _builder.Close(handle);
    }

    private void RenderEmphasis(EmphasisInline emphasis)
    {
        var type = GetEmphasisType(emphasis);
        if (type is null)
        {
            // Неизвестное выделение: показываем как написано, а не теряем
            var delimiter = new string(emphasis.DelimiterChar, emphasis.DelimiterCount);
            _builder.Append(delimiter);
            RenderInlines(emphasis);
            _builder.Append(delimiter);
            return;
        }

        var handle = _builder.Open(type.Value);
        // Цикл здесь, а не через RenderInlines: на каждый уровень вложенности выделений - на один кадр стека меньше
        for (var child = emphasis.FirstChild; child is not null; child = child.NextSibling)
        {
            RenderInline(child);
        }

        _builder.Close(handle);
    }

    private void RenderLink(LinkInline link)
    {
        var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
        var handle = IsUsableUrl(url) ? _builder.Open(TelegramEntityType.TextLink, url!.Trim()) : default;
        var start = _builder.Length;
        RenderInlines(link);
        if (!_builder.HasVisibleTextSince(start) && !string.IsNullOrWhiteSpace(url))
        {
            // Ссылка или картинка без текста: Telegram выбросит пустую ссылку целиком, показываем сам URL
            _builder.Append(url.Trim());
        }

        _builder.Close(handle);
    }

    private void RenderAutolink(AutolinkInline autolink)
    {
        if (autolink.IsEmail)
        {
            // Адрес почты Telegram распознаёт сам
            _builder.Append(autolink.Url);
            return;
        }

        var handle = IsUsableUrl(autolink.Url) ? _builder.Open(TelegramEntityType.TextLink, autolink.Url.Trim()) : default;
        _builder.Append(autolink.Url);
        _builder.Close(handle);
    }

    /// <summary>
    ///     HTML внутри абзаца: известный тег превращается в форматирование, незнакомый (<c>List&lt;int&gt;</c>,
    ///     <c>&lt;Enter&gt;</c>) выводится как написан, комментарии и объявления не видны.
    /// </summary>
    private void RenderHtmlInline(string html)
    {
        if (!HtmlTagParser.TryParse(html, 0, out var tag, out _))
        {
            // Markdig счёл это HTML, а разобрать не вышло (например, тег длиннее разумного): показываем как есть
            _builder.Append(html);
            return;
        }

        if (tag is null)
        {
            return;
        }

        if (HtmlTagNames.IsKnown(tag.Name))
        {
            ApplyHtmlTag(tag);
        }
        else
        {
            _builder.Append(html);
        }
    }

    /// <summary>
    ///     Сырой HTML: известные теги превращаются в форматирование, текст - в текст (с раскодированными сущностями
    ///     и схлопнутыми, как в браузере, пробелами), незнакомый тег - тоже в текст. Регулярных выражений нет,
    ///     разбор линейный.
    /// </summary>
    private void RenderHtml(string html)
    {
        var position = 0;
        while (position < html.Length)
        {
            var tagStart = html.IndexOf('<', position, StringComparison.Ordinal);
            var textEnd = tagStart < 0 ? html.Length : tagStart;
            if (textEnd > position)
            {
                AppendHtmlText(html[position..textEnd], true);
            }

            if (tagStart < 0)
            {
                break;
            }

            if (HtmlTagParser.TryParse(html, tagStart, out var tag, out var tagEnd))
            {
                if (tag is not null && HtmlTagNames.IsKnown(tag.Name))
                {
                    ApplyHtmlTag(tag);
                }
                else if (tag is not null)
                {
                    // Незнакомый тег - это текст: показываем как написан, без раскодирования сущностей в атрибутах
                    AppendHtmlText(html[tagStart..tagEnd], false);
                }

                position = tagEnd;
            }
            else
            {
                AppendHtmlText("<", false);
                position = tagStart + 1;
            }
        }
    }

    /// <summary>
    ///     Текст внутри HTML: пробельные символы схлопываются в один пробел, как в браузере. Пробел откладывается
    ///     до следующего видимого символа, чтобы не оставлять его перед переводом строки и в начале строки.
    /// </summary>
    /// <param name="rawText">Текст из HTML.</param>
    /// <param name="decode">Раскодировать ли HTML-сущности (<c>&amp;amp;</c> и подобные).</param>
    private void AppendHtmlText(string rawText, bool decode)
    {
        var text = decode ? WebUtility.HtmlDecode(rawText) : rawText;
        if (_openHtmlPreCount > 0)
        {
            // В <pre> пробелы и переводы строк значимы - даже если блока кода нет (внутри ссылки или спойлера)
            _builder.Append(text);
            return;
        }

        foreach (var c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                _htmlSpacePending = true;
                continue;
            }

            FlushHtmlSpace();
            _builder.Append(c);
        }
    }

    private void FlushHtmlSpace()
    {
        if (_htmlSpacePending)
        {
            _htmlSpacePending = false;
            if (!_builder.IsAtLineStart && !_builder.EndsWithSpace)
            {
                _builder.Append(' ');
            }
        }
    }

    /// <summary>
    ///     Применяет HTML-тег. Открытые теги запоминаются в стеке до конца блока: закрывающий тег закрывает ближайший
    ///     открытый с тем же именем, непарный закрывающий игнорируется, незакрытые закрываются в конце блока.
    /// </summary>
    private void ApplyHtmlTag(HtmlTag tag)
    {
        var formatting = tag.IsClosing ? null : GetHtmlFormatting(tag);
        var isBlockLevel = HtmlTagNames.IsBlockLevel(tag.Name);
        if (isBlockLevel || tag.Name is "br" or "hr" or "li" or "td" or "th")
        {
            // Дальше перевод строки или разделитель ячеек - отложенный пробел не нужен
            _htmlSpacePending = false;
        }
        else if (formatting is not null || tag.Name == "img")
        {
            // Пробел перед форматированием остаётся снаружи: "слово <b>жирно</b>" -> "слово *жирно*"
            FlushHtmlSpace();
        }

        switch (tag.Name)
        {
            case "br":
                _builder.Append('\n');
                return;
            case "hr":
                _builder.RequestNewLines(1);
                _builder.Append(ThematicBreakText);
                _builder.RequestNewLines(1);
                return;
            case "img":
                RenderHtmlImage(tag);
                return;
            case "li":
                _builder.RequestNewLines(1);
                if (!tag.IsClosing)
                {
                    _builder.Append(BulletMarker + " ");
                }

                return;
            case "td":
            case "th":
                if (!tag.IsClosing && !_builder.IsAtLineStart)
                {
                    _builder.Append(" | ");
                }

                return;
        }

        if (isBlockLevel)
        {
            _builder.RequestNewLines(1);
        }

        if (tag.IsClosing)
        {
            CloseHtmlTag(tag.Name);
            return;
        }

        if (tag.IsSelfClosing || HtmlTagNames.IsVoid(tag.Name))
        {
            return;
        }

        // Теги без форматирования тоже запоминаются: иначе их закрывающий тег закрыл бы чужой открытый тег с тем же именем
        var handle = formatting is { } value ? _builder.Open(value.Type, value.Argument) : default;
        _openHtmlTags.Add((tag.Name, handle));
        if (tag.Name == PreHtmlTag)
        {
            _openHtmlPreCount++;
        }
    }

    private void RenderHtmlImage(HtmlTag tag)
    {
        var source = tag.GetAttribute("src");
        var alternative = tag.GetAttribute("alt");
        var text = string.IsNullOrWhiteSpace(alternative) ? source : alternative;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var handle = IsUsableUrl(source) ? _builder.Open(TelegramEntityType.TextLink, source!.Trim()) : default;
        _builder.Append(text.Trim());
        _builder.Close(handle);
    }

    private void CloseHtmlTag(string name)
    {
        for (var i = _openHtmlTags.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_openHtmlTags[i].Name, name, StringComparison.Ordinal))
            {
                var handle = _openHtmlTags[i].Handle;
                _openHtmlTags.RemoveAt(i);
                if (name == PreHtmlTag)
                {
                    _openHtmlPreCount--;
                }

                _builder.Close(handle);
                return;
            }
        }
    }

    private void CloseHtmlTags()
    {
        for (var i = _openHtmlTags.Count - 1; i >= 0; i--)
        {
            _builder.Close(_openHtmlTags[i].Handle);
        }

        _openHtmlTags.Clear();
        _openHtmlPreCount = 0;
        _htmlSpacePending = false;
    }

    private static (TelegramEntityType Type, string? Argument)? GetHtmlFormatting(HtmlTag tag)
    {
        switch (tag.Name)
        {
            case "b":
            case "strong":
            case "h1":
            case "h2":
            case "h3":
            case "h4":
            case "h5":
            case "h6":
                return (TelegramEntityType.Bold, null);
            case "i":
            case "em":
            case "cite":
                return (TelegramEntityType.Italic, null);
            case "u":
            case "ins":
                return (TelegramEntityType.Underline, null);
            case "s":
            case "strike":
            case "del":
                return (TelegramEntityType.Strikethrough, null);
            case "code":
            case "kbd":
            case "samp":
            case "tt":
                return (TelegramEntityType.Code, null);
            case "pre":
                return (TelegramEntityType.Pre, null);
            case "blockquote":
                return (TelegramEntityType.Blockquote, null);
            case "tg-spoiler":
                return (TelegramEntityType.Spoiler, null);
            case "span":
                var classes = tag.GetAttribute("class");
                return classes is not null && classes.Contains("tg-spoiler", StringComparison.OrdinalIgnoreCase)
                    ? (TelegramEntityType.Spoiler, null)
                    : null;
            case "a":
                var href = tag.GetAttribute("href");
                return IsUsableUrl(href) ? (TelegramEntityType.TextLink, href!.Trim()) : null;
            default:
                return null;
        }
    }

    private static TelegramEntityType? GetEmphasisType(EmphasisInline emphasis)
    {
        return (emphasis.DelimiterChar, emphasis.DelimiterCount) switch
        {
            ('*', 2) => TelegramEntityType.Bold,
            ('*', 1) or ('_', 1) => TelegramEntityType.Italic,
            ('_', 2) => TelegramEntityType.Underline,
            ('~', 2) => TelegramEntityType.Strikethrough,
            ('|', 2) => TelegramEntityType.Spoiler,
            _ => null
        };
    }

    private static bool IsUsableUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        foreach (var c in url.AsSpan().Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Текст блока кода без пустых строк в начале и в конце (отступ первой строки сохраняется).
    /// </summary>
    private static string GetCodeText(CodeBlock code)
    {
        var lines = code.Lines;
        var first = 0;
        var last = lines.Count - 1;
        while (first <= last && lines.Lines[first].Slice.AsSpan().IsWhiteSpace())
        {
            first++;
        }

        while (last >= first && lines.Lines[last].Slice.AsSpan().IsWhiteSpace())
        {
            last--;
        }

        var content = new StringBuilder();
        for (var i = first; i <= last; i++)
        {
            if (i > first)
            {
                content.Append('\n');
            }

            content.Append(lines.Lines[i].Slice.AsSpan());
        }

        return content.ToString();
    }

    /// <summary>
    ///     Язык блока кода в том виде, в котором его примет Telegram: одно слово без пробелов и обратных кавычек.
    /// </summary>
    private static string? SanitizeLanguage(string? info)
    {
        if (string.IsNullOrWhiteSpace(info))
        {
            return null;
        }

        var language = new StringBuilder();
        foreach (var c in info.AsSpan().Trim())
        {
            if (char.IsWhiteSpace(c) || language.Length >= MaxLanguageLength)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(c) || c is '+' or '#' or '-' or '_' or '.')
            {
                language.Append(c);
            }
        }

        return language.Length > 0 ? language.ToString() : null;
    }

    private static void AppendBlockPlainText(StringBuilder output, Block block)
    {
        switch (block)
        {
            case LeafBlock { Inline: not null } leaf:
                AppendPlainChildren(output, leaf.Inline);
                break;
            case LeafBlock leaf:
                if (leaf.Lines.Count > 0)
                {
                    output.Append(leaf.Lines.ToString());
                }

                break;
            case ContainerBlock container:
                foreach (var child in container)
                {
                    if (output.Length > 0 && output[^1] != ' ')
                    {
                        output.Append(' ');
                    }

                    AppendBlockPlainText(output, child);
                }

                break;
        }
    }

    private static void AppendPlainChildren(StringBuilder output, ContainerInline container)
    {
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            AppendPlainText(output, inline);
        }
    }

    /// <summary>
    ///     Видимый текст строчных элементов без форматирования - для таблиц, которые выводятся блоком кода.
    /// </summary>
    private static void AppendPlainText(StringBuilder output, Inline inline)
    {
        switch (inline)
        {
            case LiteralInline literal:
                output.Append(literal.Content.AsSpan());
                break;
            case HtmlEntityInline entity:
                output.Append(entity.Transcoded.AsSpan());
                break;
            case CodeInline code:
                output.Append(code.Content);
                break;
            case LineBreakInline:
                output.Append(' ');
                break;
            case HtmlInline html:
                AppendPlainHtml(output, html.Tag);
                break;
            case AutolinkInline autolink:
                output.Append(autolink.Url);
                break;
            case TaskList task:
                output.Append(task.Checked ? "[x]" : "[ ]");
                break;
            case EmphasisInline emphasis when GetEmphasisType(emphasis) is null or TelegramEntityType.Spoiler:
                // Форматирования в таблице нет, а спойлер и неизвестное выделение показываем так, как они написаны
                var delimiter = new string(emphasis.DelimiterChar, emphasis.DelimiterCount);
                output.Append(delimiter);
                AppendPlainChildren(output, emphasis);
                output.Append(delimiter);
                break;
            case LinkInline link:
                AppendPlainLink(output, link);
                break;
            case ContainerInline container:
                AppendPlainChildren(output, container);
                break;
        }
    }

    /// <summary>
    ///     Ссылка или картинка в таблице: в блоке кода ссылка не нажимается, поэтому адрес пишется после текста
    ///     в скобках - <c>текст (https://...)</c>. Если текст и есть адрес или текста нет, адрес пишется один раз.
    /// </summary>
    private static void AppendPlainLink(StringBuilder output, LinkInline link)
    {
        var textStart = output.Length;
        AppendPlainChildren(output, link);
        var url = (link.GetDynamicUrl?.Invoke() ?? link.Url)?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        var text = output.ToString(textStart, output.Length - textStart).Trim();
        if (text.Length == 0)
        {
            output.Append(url);
        }
        else if (!string.Equals(text, url, StringComparison.Ordinal))
        {
            output.Append(" (").Append(url).Append(')');
        }
    }

    /// <summary>
    ///     HTML в таблице: <c>&lt;br&gt;</c> - пробел, остальные известные теги и комментарии не видны, незнакомый тег - текст.
    /// </summary>
    private static void AppendPlainHtml(StringBuilder output, string html)
    {
        if (!HtmlTagParser.TryParse(html, 0, out var tag, out _) || (tag is not null && !HtmlTagNames.IsKnown(tag.Name)))
        {
            output.Append(html);
        }
        else if (tag is { Name: "br" })
        {
            output.Append(' ');
        }
    }
}

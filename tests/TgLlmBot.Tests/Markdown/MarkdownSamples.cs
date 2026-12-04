namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Входные документы для тестов конвертера.
/// </summary>
internal static class MarkdownSamples
{
    /// <summary>
    ///     Документ, в котором есть всё сразу: для проверок разрезания на части.
    /// </summary>
    public const string Mixed = """
                                ## Раздел с **жирным** заголовком

                                Абзац с *курсивом*, __подчёркиванием__, ~~зачёркиванием~~, ||спойлером||, `кодом`, [ссылкой](https://example.com/a_(b)) и спецсимволами: 1.5 * 2 = 3, a_b, {x}, #tag, -1, +1, !важно.

                                1. Первый пункт с **жирным
                                   продолжением** на второй строке
                                   - вложенный пункт с `кодом`
                                     ```bash
                                     echo "hello" | grep h
                                     ```
                                2. Второй пункт
                                - [x] Сделано
                                - [ ] Не сделано

                                > Цитата с **жирным** текстом
                                >
                                > ```python
                                > print("в цитате")
                                >
                                > print("после пустой строки")
                                > ```

                                | Команда | Описание |
                                |---|---|
                                | `ls | wc -l` | считает файлы ||
                                | <b>html</b> | A &amp; B |

                                Текст <b>html-жирный</b><br>новая строка &copy; 👨‍👩‍👧‍👦 👍

                                ---


                                """;

    /// <summary>
    ///     Ручные случаи из аудита конвертера: экранирование, выделения, заголовки, списки, цитаты, код, таблицы, HTML,
    ///     LaTeX, расширения Markdig, ссылки, спойлеры и прочие пограничные случаи.
    /// </summary>
    public static readonly (string Name, string Markdown)[] Handmade =
    [
        // ---------- экранирование ----------
        ("esc-all-special", "Hello. World! (a) [b] {c} #d +e -f =g |h ~i >k _l *m \\ end."),
        ("esc-snake", "snake_case_name, __init__, 2*3*4 and a_b_c"),
        ("esc-backslash", "Path C:\\Users\\me and \\n and trailing \\"),
        ("esc-md-escapes", "\\*not bold\\* \\_x\\_ \\\\ \\# \\`tick\\`"),
        ("numbers", "Версия 1.2.3, цена 10.5$ (скидка -20%), 3+4=7, a|b, {x}, ~y, !z"),
        // ---------- выделения ----------
        ("emph-basic", "**bold** *italic* _italic2_ __underline__ ~~strike~~ ***bolditalic*** **bold _nested_ bold**"),
        ("emph-unclosed", "**bold not closed and *a and _b and ~~c and `d"),
        ("emph-italic-underline", "___text___ and __*a*__ and *__b__* and _a_ _b_"),
        ("emph-intraword-star", "a*b*c and foo**bar**baz"),
        ("emph-nested-same", "**a **b** c** and *a *b* c*"),
        ("emph-strike-single", "~single~ and ~~double~~"),
        // ---------- заголовки ----------
        ("heading-plain", "# Title\n\ntext"),
        ("heading-bold-whole", "## **Bold title**\n\ntext"),
        ("heading-bold-part", "### Шаг 1: **Установка** пакетов\n\ntext"),
        ("heading-code-link", "#### Title with `code` and [link](https://x.y/a_b)"),
        ("heading-setext", "Title\n=====\n\nSub\n---"),
        ("heading-empty", "#\n\ntext"),
        // ---------- списки ----------
        ("list-ordered", "1. one\n2. two\n3. three"),
        ("list-ordered-all-ones", "1. one\n1. two\n1. three"),
        ("list-ordered-start", "5. five\n6. six"),
        ("list-alpha", "a) first\nb) second\nc) third"),
        ("list-nested", "- a\n  - b\n    - c\n- d"),
        ("list-loose-two-paragraphs", "1. First paragraph of item.\n\n   Second paragraph of item.\n2. Next"),
        ("list-nested-two-paragraphs", "- top\n  - nested first para\n\n    nested second para\n- end"),
        ("list-code-in-item", "1. Install:\n   ```bash\n   npm i\n   ```\n2. Run"),
        ("list-code-in-nested-item", "1. **Backend**\n   - Install deps:\n     ```bash\n     pip install fastapi\n     ```\n   - Run it\n2. Frontend"),
        ("list-quote-in-nested-item", "- top\n  - nested\n\n    > quoted text\n- end"),
        ("list-table-in-nested-item", "- top\n  - nested\n\n    | a | b |\n    |---|---|\n    | 1 | 2 |\n- end"),
        ("list-heading-in-nested-item", "- top\n  - nested\n\n    ### Heading\n- end"),
        ("list-item-starts-with-quote", "1. > quoted\n2. next"),
        ("list-item-starts-with-code", "- ```\n  code\n  ```\n- next"),
        ("list-task", "- [ ] todo\n- [x] done"),
        ("list-task-rich", "- [x] Установить `dotnet` и **настроить** [SDK](https://dot.net)\n- [ ] **Bold** first"),
        ("list-task-nested", "- [ ] Step 1\n  - sub a\n  - sub b\n- [x] Step 2"),
        ("list-task-nested-in-nested", "- top\n  - [x] nested task with `code`"),
        ("list-plus-star", "+ plus\n* star"),
        ("list-initials", "Some text\nJ. K. Rowling wrote it"),
        ("list-para-after-nested", "- item\n  - nested\n\n  continuation para\n- next"),
        ("list-quote-list", "- > - a"),
        ("numbered-quotes", "1. > «Цитата один» — Автор\n2. > «Цитата два» — Автор"),
        // ---------- цитаты ----------
        ("quote-simple", "> quote line 1\n> quote line 2"),
        ("quote-bold-multiline", "> **bold\n> continues** after"),
        ("quote-nested", "> outer\n>\n> > inner"),
        ("quote-code", "> text\n>\n> ```python\n> print(1)\n>\n> print(2)\n> ```"),
        ("quote-list", "> - a\n> - b"),
        ("quote-alert", "> [!NOTE]\n> Important note."),
        ("quote-then-quote", "> a\n\n> b"),
        ("quote-spoiler-end", "> text ||spoiler||"),
        ("quote-table", "> | a | b |\n> |---|---|\n> | 1 | 2 |"),
        ("quote-empty", ">"),
        // ---------- код ----------
        ("code-fenced", "```csharp\nvar x = a`b \\ c; // *not* _md_\n```"),
        ("code-fenced-nolang", "```\nplain *code*\n```"),
        ("code-indented", "    indented code\n    line2"),
        ("code-lang-special", "```c++\nint x;\n```\n\n```c#\nvar y;\n```"),
        ("code-tilde-info-backtick", "~~~ a`b\ncode\n~~~"),
        ("code-empty", "```python\n```"),
        ("code-inline-backticks", "``a`b`` and ` `` ` and `C:\\`"),
        ("code-unclosed-fence", "```python\nprint(1)"),
        ("code-only-empty-part", "Текст\n\n```\n```"),
        // ---------- таблицы ----------
        ("table-simple", "| Name | Value |\n|------|-------|\n| a | 1.5 |\n| **b** | `x|y` |"),
        ("table-empty-cells-pipes", "| A | B | C |\n|---|---|---|\n| 1 || 3 |\n| 4 || 6 |"),
        ("table-entities-autolink-br", "| A | B |\n|---|---|\n| x &amp; y | <https://example.com> |\n| a<br>b | ||sp|| |"),
        ("table-grid", "+---+---+\n| a | b |\n+===+===+\n| 1 | 2 |\n+---+---+"),
        // ---------- HTML ----------
        ("html-inline-b", "Text <b>bold</b> and <i>it</i> and <u>u</u> and <code>a.b</code> and <s>s</s>"),
        ("html-inline-unclosed", "<b>unclosed bold and more"),
        ("html-br", "line one<br>line two<br/>line three"),
        ("html-block-div", "<div>\n<b>Bold</b> and 1.5 * 2 &amp; <i>x</i>\n</div>"),
        ("html-block-details", "<details>\n<summary>Click</summary>\n\nHidden *text*\n\n</details>"),
        ("html-comment-only", "<!-- only a comment -->"),
        ("html-think", "<think>\nreasoning here\n</think>\n\nAnswer."),
        ("html-entities", "A &amp; B &lt;T&gt; x&nbsp;y &copy; &#8212; &quot;q&quot;"),
        ("html-pre", "<pre>\n  indented\n    code &lt;b&gt;\n</pre>"),
        ("html-links-images", "<a href=\"https://x.y/a_(b)\">link</a> <img src=\"https://x.y/i.png\" alt=\"картинка\"> <a>no href</a>"),
        ("html-misnested", "<b>a <i>b</b> c</i> <s>d <u>e</s> f</u>"),
        // ---------- LaTeX и фигурные скобки ----------
        ("latex-inline", "Formula $\\frac{a}{b}$ and $\\sqrt{x}$ and $x^{2}$ and $\\mathbb{R}$"),
        ("latex-display", "\\[ \\sum_{i=1}^{n} x_i = \\frac{dy}{dx} \\]"),
        ("latex-dollars", "$$E = mc^2$$\n\n$$\\int_{0}^{\\infty} e^{-x} dx = 1$$"),
        ("latex-paren", "\\(\\alpha + \\beta\\)"),
        ("braces-placeholders", "Привет, {username}! Используйте {key: value}, {0}, {a, b} и f\"{name}\"."),
        ("braces-heading-attr", "# Title {#custom-id}\n\nPara {.cls}"),
        ("generic-attr-inline", "**bold**{.c} and `code`{#id}"),
        // ---------- синтаксис расширений, которых нет ----------
        ("cpp-scope", "Use std::vector::push_back or std::move и std::forward."),
        ("custom-container-inline", "This is ::marked:: text"),
        ("custom-container-block", ":::note\nInside container *text*\n:::"),
        ("definition-list", "Term\n: Definition of the term"),
        ("footnote", "Text with note[^1].\n\n[^1]: The note text."),
        ("ref-def-only", "[ref]: https://example.com"),
        ("ref-link", "See [docs][ref].\n\n[ref]: https://example.com/a_(b)"),
        // ---------- ссылки ----------
        ("link-parens", "[text](https://ex.com/a_(b)) and [t2](https://ex.com/x\\\\y)"),
        ("link-space-url", "[a](<url with space>) and [rel](/relative/path) and [anchor](#frag)"),
        ("link-empty-text", "[](https://x.com) end"),
        ("link-bold", "[**bold link**](https://x.com) and **[link in bold](https://y.com)**"),
        ("image", "![alt *text*](https://x/img.png) and ![](https://x/img2.png)"),
        ("image-in-link", "[![badge](https://x/b.svg)](https://x.com)"),
        ("autolink", "<https://example.com/a_b> and https://example.com/path_(x). and www.example.com and <user@example.com>"),
        ("autolink-in-link-text", "[see https://example.com](https://x.com)"),
        // ---------- спойлеры ----------
        ("spoiler", "||secret|| text"),
        ("spoiler-or-operator", "if a || b then c || d"),
        ("spoiler-multiline", "||multi\nline|| end"),
        ("spoiler-escaped-content", "||a\\*b|| and ||*md*||"),
        ("spoiler-intraword", "a||b||c and ||x || y||"),
        // ---------- прочее ----------
        ("hr", "a\n\n---\n\nb\n\n***\n\nc"),
        ("emoji-zwj", "👨‍👩‍👧‍👦 family 🏳️‍🌈 flag **👍** _🔥_ 1️⃣ ✅"),
        ("crlf", "line1\r\nline2\r\n\r\n**b**\r\n"),
        ("lone-surrogate", "bad \uD83D surrogate \uDC4D here"),
        ("empty", ""),
        ("whitespace", "   \n\n\t "),
        ("line-start-specials", "a > b\n\n#hashtag\n\n+1 vote\n\n-1 vote\n\n> real quote"),
        ("zero-char", "a\u0000b")
    ];
}

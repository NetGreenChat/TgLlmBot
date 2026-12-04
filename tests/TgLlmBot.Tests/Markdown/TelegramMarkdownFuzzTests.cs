using System.Text;

namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Случайные документы (детерминированно, с фиксированным зерном): из похожих на ответы LLM блоков и из «каши»
///     служебных символов. Каждый документ и каждая его часть - корректный MarkdownV2, части не длиннее лимита
///     и вместе дают тот же видимый текст, что и цельное сообщение.
/// </summary>
public class TelegramMarkdownFuzzTests
{
    private static readonly string[] Words =
    [
        "слово", "text", "код", "value", "Привет", "x", "1.5", "2024", "a_b", "C#", "C++", "v1.2.3", "50%", "👍", "👨‍👩‍👧", "🏳️‍🌈", "e.g.", "(note)", "[1]", "{x}",
        "a|b", "~", ">", "#tag", "+1", "-1", "=", "!", "\\", "path\\to", "std::vec", "&amp;", "&lt;b&gt;", "$x_{i}$", "*", "_", "`", "**", "__", "||", "a || b",
        "<br>", "<b>b</b>", "<i>", "</u>", "<a href=\"https://x.y/(a)\">", "Task<T>", "List<int>", "<Enter>", "<pod-name>", "</T>", "<input type=\"text\">",
        "<pre>", "</pre>", "<tg-spoiler>", "</tg-spoiler>"
    ];

    private static readonly string[] Soup =
    [
        "_", "*", "[", "]", "(", ")", "~", "`", ">", "#", "+", "-", "=", "|", "{", "}", ".", "!", "\\", " ", " ", "\n", "\n\n", "a", "b", "я", "1", "👍", "<", "&",
        ":", "\"", "'", "    ", "- ", "1. ", "> ", "```", "~~", "||", "**", "__", "<b>", "</b>", "&amp;", "http://x.y", "\t", "​", "\r\n", "- [x] ", "| a |",
        "<T>", "</T>", "<x y=\"1\">", "7. ", "<pre>", "<code>", "<style>\n", "</style>", "<script>"
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomDocuments_AreValidAndSplitConsistently(int seed)
    {
        var random = new DeterministicRandom(seed);
        for (var i = 0; i < 400; i++)
        {
            AssertDocument(Document(random));
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void SymbolSoup_IsValidAndSplitConsistently(int seed)
    {
        var random = new DeterministicRandom(seed);
        for (var i = 0; i < 1500; i++)
        {
            AssertDocument(SoupDocument(random));
        }
    }

    private static void AssertDocument(string markdown)
    {
        var solid = ConversionAssert.Solid(markdown);
        foreach (var limit in new[] { ConversionAssert.DefaultLimit, 120, 24 })
        {
            var parts = ConversionAssert.Parts(markdown, limit);
            Assert.Equal(ConversionAssert.WithoutWhitespace(solid.Text), ConversionAssert.WithoutWhitespace(ConversionAssert.VisibleText(parts)));
        }
    }

    private static string Inline(DeterministicRandom random, int depth)
    {
        var builder = new StringBuilder();
        var count = random.Next(1, 6);
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            switch (random.Next(depth > 2 ? 3 : 16))
            {
                case 0:
                case 1:
                case 2:
                    builder.Append(Words[random.Next(Words.Length)]);
                    break;
                case 3:
                    builder.Append("**").Append(Inline(random, depth + 1)).Append("**");
                    break;
                case 4:
                    builder.Append('*').Append(Inline(random, depth + 1)).Append('*');
                    break;
                case 5:
                    builder.Append('_').Append(Inline(random, depth + 1)).Append('_');
                    break;
                case 6:
                    builder.Append("~~").Append(Inline(random, depth + 1)).Append("~~");
                    break;
                case 7:
                    builder.Append("__").Append(Inline(random, depth + 1)).Append("__");
                    break;
                case 8:
                    builder.Append('`').Append(random.Next(2) == 0 ? "code.x()" : "a\\b*c_d").Append('`');
                    break;
                case 9:
                    builder.Append('[').Append(Inline(random, depth + 1)).Append("](https://example.com/a_(b)?q=1)");
                    break;
                case 10:
                    builder.Append("![alt ").Append(Words[random.Next(Words.Length)]).Append("](https://x.y/i.png)");
                    break;
                case 11:
                    builder.Append("<https://example.com/x_y>");
                    break;
                case 12:
                    builder.Append("https://example.com/path.html");
                    break;
                case 13:
                    builder.Append("||").Append(Inline(random, depth + 1)).Append("||");
                    break;
                case 14:
                    builder.Append("***").Append(Inline(random, depth + 1)).Append("***");
                    break;
                default:
                    builder.Append("<b>").Append(Inline(random, depth + 1)).Append("</b>");
                    break;
            }
        }

        return builder.ToString();
    }

    private static string Indent(string text, string padding)
    {
        return string.Join("\n", text.Split('\n').Select(line => line.Length == 0 ? line : padding + line));
    }

    private static string Block(DeterministicRandom random, int depth)
    {
        switch (random.Next(depth > 2 ? 2 : 12))
        {
            case 0:
            case 1:
                return Inline(random, 0) + (random.Next(3) == 0 ? "\n" + Inline(random, 0) : string.Empty);
            case 2:
                return new string('#', random.Next(1, 7)) + " " + Inline(random, 0);
            case 3:
            case 4:
            {
                var ordered = random.Next(2) == 0;
                var task = !ordered && random.Next(3) == 0;
                var builder = new StringBuilder();
                var items = random.Next(1, 4);
                // Номера подряд, все одинаковые, обратный отсчёт или как попало
                var numbering = random.Next(4);
                for (var i = 0; i < items; i++)
                {
                    string marker;
                    if (ordered)
                    {
                        var number = numbering switch
                        {
                            0 => i + 1,
                            1 => 1,
                            2 => items - i,
                            _ => random.Next(0, 3000)
                        };
                        marker = number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". ";
                    }
                    else if (task)
                    {
                        marker = random.Next(2) == 0 ? "- [ ] " : "- [x] ";
                    }
                    else
                    {
                        marker = "- ";
                    }

                    var padding = new string(' ', marker.Length);
                    var body = random.Next(4) == 0 ? Block(random, depth + 1) : Inline(random, 0);
                    builder.Append(marker).Append(Indent(body, padding).TrimStart()).Append('\n');
                    if (random.Next(3) == 0)
                    {
                        builder.Append('\n').Append(Indent(Block(random, depth + 1), padding)).Append('\n');
                    }
                }

                return builder.ToString().TrimEnd('\n');
            }
            case 5:
                return Indent(Block(random, depth + 1), "> ");
            case 6:
                return "```" + (random.Next(2) == 0 ? "python" : string.Empty) + "\nprint('a`b' \\\\ x)\n" + (random.Next(3) == 0 ? "\n" : string.Empty) + "x = [1, 2]\n```";
            case 7:
                return "| A | B |\n|---|---|\n| " + Inline(random, 2) + " | " + Inline(random, 2) + " |\n| 1 || 2 |";
            case 8:
                return "---";
            case 9:
                return "<div>\n<b>html</b> " + Inline(random, 2) + "\n</div>";
            case 10:
                // Строка из одного незнакомого тега: не HTML-блок, а текст
                return (random.Next(2) == 0 ? "<filename>" : "</T>") + "\n" + Inline(random, 0) + "\n" + Inline(random, 0);
            default:
                return "    indented code `x`";
        }
    }

    private static string Document(DeterministicRandom random)
    {
        var count = random.Next(1, 5);
        return string.Join("\n\n", Enumerable.Range(0, count).Select(_ => Block(random, 0)));
    }

    private static string SoupDocument(DeterministicRandom random)
    {
        var builder = new StringBuilder();
        var count = random.Next(1, 30);
        for (var i = 0; i < count; i++)
        {
            builder.Append(Soup[random.Next(Soup.Length)]);
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Простой детерминированный генератор (xorshift64*): документы одинаковы на любой платформе и версии .NET.
    /// </summary>
    private sealed class DeterministicRandom
    {
        private ulong _state;

        public DeterministicRandom(int seed)
        {
            _state = ((ulong) (uint) seed * 0x9E3779B97F4A7C15UL) | 1UL;
        }

        /// <summary>
        ///     Число в [0, <paramref name="maxExclusive" />).
        /// </summary>
        public int Next(int maxExclusive)
        {
            return Next(0, maxExclusive);
        }

        /// <summary>
        ///     Число в [<paramref name="minInclusive" />, <paramref name="maxExclusive" />).
        /// </summary>
        public int Next(int minInclusive, int maxExclusive)
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            var value = _state * 0x2545F4914F6CDD1DUL;
            return minInclusive + (int) ((value >> 33) % (ulong) (maxExclusive - minInclusive));
        }
    }
}

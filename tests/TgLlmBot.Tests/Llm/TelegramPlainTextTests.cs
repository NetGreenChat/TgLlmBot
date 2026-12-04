using System.Text;
using TgLlmBot.Commands.ChatWithLlm.Services;

namespace TgLlmBot.Tests.Llm;

public class TelegramPlainTextTests
{
    [Fact]
    public void Split_NeverExceedsLimitAndNeverBreaksSurrogatePairs()
    {
        // Сплошные эмодзи без пробелов: резать можно только по лимиту, и лимит нечётный -
        // граница обязательно попадает посреди пары
        var text = string.Concat(Enumerable.Repeat("😀", 5000));

        var chunks = TelegramPlainText.Split(text, 4095);

        Assert.True(chunks.Count > 1);
        foreach (var chunk in chunks)
        {
            Assert.InRange(chunk.Length, 1, 4095);
            Assert.False(char.IsLowSurrogate(chunk[0]));
            Assert.False(char.IsHighSurrogate(chunk[^1]));
            // Строгий UTF-8 энкодер падает на половинке суррогатной пары
            _ = new UTF8Encoding(false, true).GetByteCount(chunk);
        }

        Assert.Equal(text, string.Concat(chunks));
    }

    [Fact]
    public void Split_UsesTelegramLimitByDefault()
    {
        var text = string.Join(' ', Enumerable.Repeat("слово", 3000));

        var chunks = TelegramPlainText.Split(text);

        Assert.All(chunks, static chunk => Assert.InRange(chunk.Length, 1, TelegramPlainText.MessageMaxLength));
        Assert.Equal(text.Replace(" ", string.Empty, StringComparison.Ordinal), string.Concat(chunks).Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Split_PrefersParagraphBoundaries()
    {
        var first = new string('а', 3000);
        var second = new string('б', 3000);

        var chunks = TelegramPlainText.Split(first + "\n\n" + second);

        Assert.Equal([first, second], chunks);
    }

    [Fact]
    public void Split_ReturnsNothingForWhitespace()
    {
        Assert.Empty(TelegramPlainText.Split("  \n\n  "));
    }

    [Theory]
    [InlineData(@"Точка\. Скобки \(вот\)\!", "Точка. Скобки (вот)!")]
    [InlineData("*Раздел 1*\n\nЭто *текст* и _курсив_, __подчёркнутое__ и ~зачёркнутое~", "Раздел 1\n\nЭто текст и курсив, подчёркнутое и зачёркнутое")]
    [InlineData("Секрет: ||спойлер||", "Секрет: спойлер")]
    [InlineData(@"Смотри [документацию](https://example.com/a\)b)", "Смотри документацию (https://example.com/a)b)")]
    [InlineData("[https://example.com](https://example.com)", "https://example.com")]
    [InlineData("Привет, [Иван](tg://user?id=1001)!", "Привет, Иван!")]
    [InlineData("Огонь ![🔥](tg://emoji?id=5368324170671202286)", "Огонь 🔥")]
    [InlineData("Код `var x \\= 1;` внутри", "Код var x = 1; внутри")]
    [InlineData("```csharp\nvar s = \"\\`\";\n```", "var s = \"`\";\n")]
    [InlineData(">Цитата\n>вторая строка\nобычный текст", "Цитата\nвторая строка\nобычный текст")]
    [InlineData("**>Раскрывающаяся\n>цитата||", "Раскрывающаяся\nцитата")]
    [InlineData("Непарная * звёздочка и [скобка", "Непарная  звёздочка и [скобка")]
    public void FromMarkdownV2_StripsMarkup(string markdownV2, string expected)
    {
        Assert.Equal(expected, TelegramPlainText.FromMarkdownV2(markdownV2));
    }
}

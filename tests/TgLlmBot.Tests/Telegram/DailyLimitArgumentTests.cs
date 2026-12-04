using TgLlmBot.Commands.Shared.Limits;

namespace TgLlmBot.Tests.Telegram;

public class DailyLimitArgumentTests
{
    [Theory]
    [InlineData("off")]
    [InlineData("OFF")]
    [InlineData(" Off ")]
    [InlineData("-1")]
    public void TryParse_RecognizesRemoval(string text)
    {
        Assert.True(DailyLimitArgument.TryParse(text, out var argument));
        Assert.True(argument.IsRemoval);
        Assert.Null(argument.Limit);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("5", 5)]
    [InlineData(" 42 ", 42)]
    [InlineData("007", 7)]
    [InlineData("2147483647", int.MaxValue)]
    public void TryParse_RecognizesLimit(string text, int expected)
    {
        Assert.True(DailyLimitArgument.TryParse(text, out var argument));
        Assert.False(argument.IsRemoval);
        Assert.Equal(expected, argument.Limit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("-2")]
    [InlineData("+5")]
    [InlineData("5 сообщений")]
    [InlineData("1.5")]
    [InlineData("1,5")]
    [InlineData("1 000")]
    [InlineData("2147483648")]
    [InlineData("offf")]
    [InlineData("выкл")]
    public void TryParse_RejectsGarbage(string? text)
    {
        Assert.False(DailyLimitArgument.TryParse(text, out var argument));
        Assert.Null(argument);
    }
}

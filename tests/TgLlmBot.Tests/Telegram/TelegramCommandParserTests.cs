using TgLlmBot.CommandDispatcher.Parsing;

namespace TgLlmBot.Tests.Telegram;

public class TelegramCommandParserTests
{
    private const string BotUsername = "TestBot";

    [Theory]
    [InlineData("!help", "!help", "")]
    [InlineData("!HELP", "!help", "")]
    [InlineData("  !ping  ", "!ping", "")]
    [InlineData("!Chat_Role ты пират", "!chat_role", "ты пират")]
    [InlineData("!chat_role_show please", "!chat_role_show", "please")]
    [InlineData("!chat_role_reset@TestBot", "!chat_role_reset", "")]
    [InlineData("!chat_role_reset@testbot", "!chat_role_reset", "")]
    [InlineData("!personal_role_show@TestBot", "!personal_role_show", "")]
    [InlineData("!chat_role@TestBot Будь Пиратом", "!chat_role", "Будь Пиратом")]
    [InlineData("!chat_roles", "!chat_roles", "")]
    [InlineData("!Set_Chat_Limit 5", "!set_chat_limit", "5")]
    [InlineData("!set_limit   off  ", "!set_limit", "off")]
    [InlineData("!sticker balzac", "!sticker", "balzac")]
    public void TryParse_SplitsNameAndArguments(string text, string expectedName, string expectedArguments)
    {
        var parsed = TelegramCommandParser.TryParse(text, BotUsername, out var command);

        Assert.True(parsed);
        Assert.NotNull(command);
        Assert.Equal(expectedName, command.Name);
        Assert.Equal(expectedArguments, command.Arguments);
    }

    [Fact]
    public void TryParse_KeepsArgumentsCaseAndLineBreaks()
    {
        var parsed = TelegramCommandParser.TryParse("!chat_role\nОтвечай КРАТКО.\n\nВсегда.", BotUsername, out var command);

        Assert.True(parsed);
        Assert.Equal("!chat_role", command!.Name);
        Assert.Equal("Отвечай КРАТКО.\n\nВсегда.", command.Arguments);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("help")]
    [InlineData("Альфа !help")]
    [InlineData("!")]
    [InlineData("! help")]
    [InlineData("!help@OtherBot")]
    [InlineData("!chat_role@OtherBot ты пират")]
    [InlineData("!help@")]
    public void TryParse_RejectsTextThatIsNotACommandOfThisBot(string? text)
    {
        var parsed = TelegramCommandParser.TryParse(text, BotUsername, out var command);

        Assert.False(parsed);
        Assert.Null(command);
    }

    [Fact]
    public void TryParse_WithoutKnownUsername_RejectsAddressedCommand()
    {
        Assert.False(TelegramCommandParser.TryParse("!help@TestBot", null, out _));
        Assert.True(TelegramCommandParser.TryParse("!help", null, out _));
    }
}

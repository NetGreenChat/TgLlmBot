using TgLlmBot.Commands.Sticker;

namespace TgLlmBot.Tests.Telegram;

public class StickerLookupTests
{
    [Theory]
    [InlineData("alz", true)]
    [InlineData("ALZ", true)]
    [InlineData(" hands ", true)]
    [InlineData("balzac", false)]
    [InlineData("handsome", false)]
    [InlineData("alz hands", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKnownSticker_RequiresExactName(string? name, bool expected)
    {
        Assert.Equal(expected, SendStickerCommandHandler.IsKnownSticker(name));
    }
}

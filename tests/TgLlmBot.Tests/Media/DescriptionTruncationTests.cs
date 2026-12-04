using System.Text;
using TgLlmBot.Services.Media;
using TgLlmBot.Utils;

namespace TgLlmBot.Tests.Media;

public class DescriptionTruncationTests
{
    [Theory]
    [InlineData(MediaDescriptionLimits.ShortMaxLength - 2)]
    [InlineData(MediaDescriptionLimits.ShortMaxLength - 1)]
    [InlineData(MediaDescriptionLimits.ShortMaxLength)]
    public void Truncate_NeverLeavesHalfOfEmoji(int emojiPosition)
    {
        // Ровно так описание стикера и не сохранялось: "\uD83D at index 999"
        var description = new string('а', emojiPosition) + "😀😀😀" + " хвост";

        var truncated = TextTruncation.Truncate(description, MediaDescriptionLimits.ShortMaxLength);

        Assert.True(truncated.Length <= MediaDescriptionLimits.ShortMaxLength);
        Assert.EndsWith("…", truncated, StringComparison.Ordinal);
        var strictUtf8 = new UTF8Encoding(false, true);
        Assert.Equal(truncated, strictUtf8.GetString(strictUtf8.GetBytes(truncated)));
    }

    [Fact]
    public void Truncate_KeepsShortDescriptionIntact()
    {
        const string description = "Кот 😀 машет лапой";

        Assert.Equal(description, TextTruncation.Truncate(description, MediaDescriptionLimits.ShortMaxLength));
    }
}

using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Llm;

public class EmbeddedMediaLineTests
{
    private static DbChatMessageMedia Sticker()
    {
        return new()
        {
            Order = 1,
            Kind = DbMediaKind.Sticker,
            FileUniqueId = "tgs",
            IsAnimated = true,
            Emoji = "😀"
        };
    }

    [Fact]
    public void WithoutRenderingNote_PointsToMediaPartOnly()
    {
        var line = ChatTranscriptFormat.FormatEmbeddedMediaLine(Sticker(), 1, 1, 2, false);

        Assert.StartsWith("[", line, StringComparison.Ordinal);
        Assert.EndsWith("]", line, StringComparison.Ordinal);
        Assert.Contains("медиа-часть 2", line, StringComparison.Ordinal);
        Assert.DoesNotContain("серым", line, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderedAnimation_CarriesBackgroundNote()
    {
        var line = ChatTranscriptFormat.FormatEmbeddedMediaLine(
            Sticker(),
            1,
            1,
            1,
            false,
            PreparedMedia.RenderedAnimationBackgroundNote);

        Assert.Contains("медиа-часть 1", line, StringComparison.Ordinal);
        Assert.Contains("заменён ровным серым", line, StringComparison.Ordinal);
        Assert.EndsWith("]", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
    }
}

using System.Text;
using Microsoft.Extensions.AI;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Media;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class EmbeddedMediaBudgetTests
{
    /// <summary>
    ///     Лимит тела запроса у vLLM.
    /// </summary>
    private const int VllmBodyLimitBytes = 32 * 1024 * 1024;

    private const long MegaByte = 1024 * 1024;

    [Fact]
    public void Budget_IsWellBelowVllmBodyLimit()
    {
        Assert.True(EmbeddedMediaBudget.MaxRequestChars < VllmBodyLimitBytes * 3L / 4);
    }

    [Fact]
    public void EstimateDataUrlChars_IsBase64OfFileSize()
    {
        Assert.Equal(4 + 64, EmbeddedMediaBudget.EstimateDataUrlChars(1));
        Assert.Equal(4 + 64, EmbeddedMediaBudget.EstimateDataUrlChars(3));
        Assert.Equal(8 + 64, EmbeddedMediaBudget.EstimateDataUrlChars(4));
        Assert.Equal((13 * MegaByte + 2) / 3 * 4 + 64, EmbeddedMediaBudget.EstimateDataUrlChars(13 * MegaByte));
    }

    [Fact]
    public void Budget_TakesTextOfRequestIntoAccount()
    {
        var budget = new EmbeddedMediaBudget(10_000_000);

        Assert.Equal(EmbeddedMediaBudget.MaxRequestChars - 10_000_000, budget.Limit);
        Assert.Equal(budget.Limit, budget.Remaining);
        Assert.Equal(0, new EmbeddedMediaBudget(EmbeddedMediaBudget.MaxRequestChars + 1).Limit);
    }

    [Fact]
    public void Budget_DoesNotLetTwoBigVideosIn()
    {
        // Два видео по 13 МБ: раньше оба уезжали в запрос, и vLLM отвечал 400 на весь запрос
        var budget = new EmbeddedMediaBudget(200_000);

        Assert.True(budget.MayFit(13 * MegaByte));
        Assert.True(budget.TryConsume(EmbeddedMediaBudget.EstimateDataUrlChars(13 * MegaByte)));
        Assert.False(budget.MayFit(13 * MegaByte));
        Assert.False(budget.TryConsume(EmbeddedMediaBudget.EstimateDataUrlChars(13 * MegaByte)));
        Assert.True(budget.MayFit(1 * MegaByte));
    }

    [Fact]
    public void Budget_RejectsFileThatCannotFitBeforeDownload()
    {
        var budget = new EmbeddedMediaBudget(0);

        // 20 МБ - это ~26,7 млн символов base64: больше всего бюджета
        Assert.False(budget.MayFit(20 * MegaByte));
        Assert.True(budget.MayFit(17 * MegaByte));
        // Размер неизвестен - решать придётся по скачанному файлу
        Assert.True(budget.MayFit(null));
    }

    [Fact]
    public async Task RequestFilledUpToBudget_StaysBelowVllmBodyLimit()
    {
        // Текст запроса на ~300 КБ кириллицы и вложение ровно на весь оставшийся бюджет
        var text = string.Concat(Enumerable.Repeat("Сообщение участника чата с кириллицей и \"кавычками\".\n", 6000));
        var textBytes = Encoding.UTF8.GetByteCount(text) * 11L / 10;
        var budget = new EmbeddedMediaBudget(textBytes);
        var payloadBytes = (int) ((budget.Remaining - 64) / 4 * 3);
        var video = PreparedMedia.VideoFile(new byte[payloadBytes], "video/mp4");
        Assert.True(budget.TryConsume(video.DataUrl.Length));
        using var server = new FakeLlmServer();
        using var client = new MultimodalChatClient(server.CreateChatClient(), false);

        await client.GetResponseAsync(
            [
                new(ChatRole.System, "Системный промпт"),
                new(ChatRole.User, [new AttachedMediaContent(video), new TextContent(text)])
            ],
            new ChatOptions(),
            TestContext.Current.CancellationToken);

        var bodyBytes = Encoding.UTF8.GetByteCount(Assert.Single(server.Requests));
        Assert.InRange(bodyBytes, EmbeddedMediaBudget.MaxRequestChars - 100_000, EmbeddedMediaBudget.MaxRequestChars + 100_000);
        Assert.True(bodyBytes < VllmBodyLimitBytes);
    }
}

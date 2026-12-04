using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Commands.Sticker;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.SelfInformation;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public sealed class SendStickerCommandHandlerTests : IDisposable
{
    private readonly FakeBotApi _api = new();
    private readonly SendStickerCommandHandler _handler;
    private readonly RecordingMessageStorage _storage = new();

    public SendStickerCommandHandlerTests()
    {
        var self = new DefaultTelegramSelfInformation();
        self.SetSelf(TestMessages.User(FakeBotApi.BotId, FakeBotApi.BotUsername, true));
        var responder = new DefaultTelegramCommandResponder(_api.CreateClient(), _storage, self, NullLogger<DefaultTelegramCommandResponder>.Instance);
        _handler = new(responder);
    }

    public void Dispose()
    {
        _api.Dispose();
    }

    [Theory]
    [InlineData("alz")]
    [InlineData("hands")]
    public async Task Sticker_IsStoredWithKnownDescription(string name)
    {
        var request = TestMessages.Text($"!sticker {name}");
        var expected = name == "alz" ? EmbeddedResources.Alz : EmbeddedResources.Hands;

        await _handler.HandleAsync(new(request, UpdateType.Message, TestMessages.User(FakeBotApi.BotId, FakeBotApi.BotUsername, true), name), CancellationToken.None);

        Assert.Single(_api.CallsOf("sendPhoto"));
        Assert.Single(_storage.Stored);
        // Картинку бот знает сам: в историю она уходит готовой, мимо vision-модели
        var photo = Assert.Single(_storage.UpdatedMedia);
        Assert.Equal(DbMediaRecognitionStatus.Ready, photo.Status);
        Assert.Equal(expected.Description, photo.ShortDescription);
    }

    [Fact]
    public void EmbeddedImages_HaveContentAndDescription()
    {
        foreach (var image in new[] { EmbeddedResources.No, EmbeddedResources.Stop, EmbeddedResources.Alz, EmbeddedResources.Hands })
        {
            using var content = image.OpenRead();
            Assert.True(content.Length > 1000, image.FileName);
            Assert.False(content.CanWrite);
            Assert.EndsWith(".jpg", image.FileName, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', image.Description);
            Assert.True(image.Description.Length is > 50 and < 1000, image.FileName);
        }
    }
}

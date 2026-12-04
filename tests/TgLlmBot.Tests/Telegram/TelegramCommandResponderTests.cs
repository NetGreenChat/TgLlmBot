using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.SelfInformation;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public sealed class TelegramCommandResponderTests : IDisposable
{
    private readonly FakeBotApi _api = new();
    private readonly DefaultTelegramCommandResponder _responder;
    private readonly RecordingMessageStorage _storage = new();

    public TelegramCommandResponderTests()
    {
        var self = new DefaultTelegramSelfInformation();
        self.SetSelf(TestMessages.User(FakeBotApi.BotId, FakeBotApi.BotUsername, true));
        _responder = new(_api.CreateClient(), _storage, self, NullLogger<DefaultTelegramCommandResponder>.Instance);
    }

    public void Dispose()
    {
        _api.Dispose();
    }

    [Fact]
    public async Task Reply_IsSentAsReplyThatSurvivesDeletionAndIsStored()
    {
        var request = TestMessages.Text("!ping");

        var response = await _responder.ReplyAsync(request, "Pong", ParseMode.None, CancellationToken.None);

        var call = Assert.Single(_api.CallsOf("sendMessage"));
        var replyParameters = call.Body["reply_parameters"]!.AsObject();
        Assert.Equal(request.MessageId, replyParameters["message_id"]!.GetValue<int>());
        Assert.True(replyParameters["allow_sending_without_reply"]!.GetValue<bool>());
        Assert.Null(call.Body["message_thread_id"]);
        var stored = Assert.Single(_storage.Stored);
        Assert.Same(response, stored);
        Assert.Equal(FakeBotApi.BotId, stored.From!.Id);
    }

    [Fact]
    public async Task Reply_InForumTopic_GoesToSameTopic()
    {
        var request = TestMessages.Text("!ping");
        request.IsTopicMessage = true;
        request.MessageThreadId = 77;

        await _responder.ReplyAsync(request, "Pong", ParseMode.None, CancellationToken.None);

        var call = Assert.Single(_api.CallsOf("sendMessage"));
        Assert.Equal(77, call.Body["message_thread_id"]!.GetValue<int>());
    }

    [Fact]
    public async Task Reply_InReplyThreadOfRegularChat_DoesNotPassThread()
    {
        var request = TestMessages.Text("!ping");
        request.IsTopicMessage = false;
        request.MessageThreadId = 77;

        await _responder.ReplyAsync(request, "Pong", ParseMode.None, CancellationToken.None);

        var call = Assert.Single(_api.CallsOf("sendMessage"));
        Assert.Null(call.Body["message_thread_id"]);
    }

    [Fact]
    public async Task PhotoReply_IsSentAndStored()
    {
        var request = TestMessages.Text("!chat_role x");

        await _responder.ReplyWithPhotoAsync(request, EmbeddedResources.No, "❌ нельзя", ParseMode.None, CancellationToken.None);

        var call = Assert.Single(_api.CallsOf("sendPhoto"));
        Assert.Equal("❌ нельзя", FakeBotApi.GetString(call.Body, "caption"));
        var replyParameters = JsonNode.Parse(FakeBotApi.GetString(call.Body, "reply_parameters")!)!.AsObject();
        Assert.True(replyParameters["allow_sending_without_reply"]!.GetValue<bool>());
        Assert.Single(_storage.Stored);
    }

    [Fact]
    public async Task AccessDenied_StoresKnownDescriptionOfThePicture()
    {
        await _responder.ReplyAccessDeniedAsync(TestMessages.Text("!limit 5"), "❌ Только администраторы могут менять лимиты", CancellationToken.None);

        // Что на картинке «нет», бот знает и сам: описание готово сразу, vision-модели делать нечего
        var photo = Assert.Single(_storage.UpdatedMedia);
        Assert.Equal(DbMediaKind.Photo, photo.Kind);
        Assert.Equal(DbMediaRecognitionStatus.Ready, photo.Status);
        Assert.Equal(EmbeddedResources.No.Description, photo.ShortDescription);
    }

    [Fact]
    public async Task PhotoDescriptionFailure_DoesNotBreakTheReply()
    {
        _storage.FailUpdateWith = new InvalidOperationException("db is down");

        var response = await _responder.ReplyAccessDeniedAsync(TestMessages.Text("!limit 5"), "❌ нельзя", CancellationToken.None);

        Assert.NotNull(response);
        Assert.Single(_api.CallsOf("sendPhoto"));
        Assert.Single(_storage.Stored);
    }

    [Fact]
    public async Task StorageFailure_DoesNotTurnIntoSecondReply()
    {
        _storage.FailWith = new InvalidOperationException("db is down");

        var response = await _responder.ReplyAsync(TestMessages.Text("!ping"), "Pong", ParseMode.None, CancellationToken.None);

        Assert.NotNull(response);
        Assert.Single(_api.CallsOf("sendMessage"));
    }
}

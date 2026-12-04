using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.Shared.Admins;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public sealed class ChatAdminVerifierTests : IDisposable
{
    private readonly FakeBotApi _api = new();
    private readonly DefaultChatAdminVerifier _verifier;

    public ChatAdminVerifierTests()
    {
        _verifier = new(_api.CreateClient());
    }

    public void Dispose()
    {
        _api.Dispose();
    }

    [Fact]
    public async Task PrivateChat_IsAllowedWithoutAskingTelegram()
    {
        var message = TestMessages.Text("!chat_role x", BotHarness.PrivateChatId);

        Assert.True(await _verifier.IsAdminAsync(message, CancellationToken.None));
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task AnonymousGroupAdmin_IsAllowed()
    {
        var message = TestMessages.Text("!chat_role x", fromId: 1087968824);
        message.From!.IsBot = true;
        message.SenderChat = new() { Id = BotHarness.GroupChatId, Type = ChatType.Supergroup, Title = "Чат" };

        Assert.True(await _verifier.IsAdminAsync(message, CancellationToken.None));
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task MessageOnBehalfOfAnotherChat_IsDenied()
    {
        var message = TestMessages.Text("!chat_role x", fromId: 136817688);
        message.SenderChat = new() { Id = -1009999, Type = ChatType.Channel, Title = "Чужой канал" };

        Assert.False(await _verifier.IsAdminAsync(message, CancellationToken.None));
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task Creator_IsAllowed()
    {
        _api.ChatMember = static (_, userId) => $$"""{"status":"creator","user":{"id":{{userId}},"is_bot":false,"first_name":"O"},"is_anonymous":false}""";

        Assert.True(await _verifier.IsAdminAsync(TestMessages.Text("!set_limit 1"), CancellationToken.None));
        var call = Assert.Single(_api.CallsOf("getChatMember"));
        Assert.Equal(BotHarness.GroupChatId, FakeBotApi.GetLong(call.Body, "chat_id"));
        Assert.Equal(TestMessages.UserId, FakeBotApi.GetLong(call.Body, "user_id"));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public async Task Administrator_NeedsChangeInfoOrRestrictMembers(bool canChangeInfo, bool canRestrictMembers, bool expected)
    {
        _api.ChatMember = (_, userId) => Administrator(userId, canChangeInfo, canRestrictMembers);

        Assert.Equal(expected, await _verifier.IsAdminAsync(TestMessages.Text("!set_limit 1"), CancellationToken.None));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("left")]
    public async Task RegularParticipant_IsDenied(string status)
    {
        _api.ChatMember = (_, userId) => $$$"""{"status":"{{{status}}}","user":{"id":{{{userId}}},"is_bot":false,"first_name":"U"}}""";

        Assert.False(await _verifier.IsAdminAsync(TestMessages.Text("!chat_role x"), CancellationToken.None));
    }

    [Fact]
    public async Task RestrictedParticipant_IsDenied()
    {
        _api.ChatMember = static (_, userId) =>
            $$"""
              {"status":"restricted","user":{"id":{{userId}},"is_bot":false,"first_name":"U"},"is_member":true,"can_send_messages":true,
               "can_send_audios":true,"can_send_documents":true,"can_send_photos":true,"can_send_videos":true,"can_send_video_notes":true,
               "can_send_voice_notes":true,"can_send_polls":true,"can_send_other_messages":true,"can_add_web_page_previews":true,
               "can_change_info":true,"can_invite_users":true,"can_pin_messages":true,"can_manage_topics":true,"until_date":0}
              """;

        Assert.False(await _verifier.IsAdminAsync(TestMessages.Text("!chat_role x"), CancellationToken.None));
    }

    [Fact]
    public async Task GroupMessageWithoutAuthor_IsDenied()
    {
        var message = TestMessages.Text("!chat_role x");
        message.From = null;

        Assert.False(await _verifier.IsAdminAsync(message, CancellationToken.None));
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task Channel_IsDenied()
    {
        var message = new Message
        {
            Id = 1,
            Date = DateTime.UtcNow,
            Chat = new() { Id = -1005, Type = ChatType.Channel, Title = "Канал" },
            Text = "!chat_role x"
        };

        Assert.False(await _verifier.IsAdminAsync(message, CancellationToken.None));
    }

    private static string Administrator(long userId, bool canChangeInfo, bool canRestrictMembers)
    {
        static string Bool(bool value)
        {
            return value ? "true" : "false";
        }

        return $$"""
                 {"status":"administrator","user":{"id":{{userId}},"is_bot":false,"first_name":"A"},"can_be_edited":false,"is_anonymous":false,
                  "can_manage_chat":true,"can_delete_messages":true,"can_manage_video_chats":false,"can_restrict_members":{{Bool(canRestrictMembers)}},
                  "can_promote_members":false,"can_change_info":{{Bool(canChangeInfo)}},"can_invite_users":true,"can_post_stories":false,
                  "can_edit_stories":false,"can_delete_stories":false,"can_pin_messages":false}
                 """;
    }
}

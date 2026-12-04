using System.Text.Json.Nodes;

namespace TgLlmBot.Tests.Telegram.Fakes;

/// <summary>
///     JSON апдейтов Bot API для фейкового <c>getUpdates</c>.
/// </summary>
internal static class TestUpdates
{
    private static int _nextUpdateId = 1;

    public static string Message(long chatId, int messageId, string text, DateTimeOffset? date = null, long fromId = TestMessages.UserId)
    {
        return Update("message", MessageJson(chatId, messageId, text, date, fromId));
    }

    public static string EditedMessage(long chatId, int messageId, string text, DateTimeOffset? date = null, long fromId = TestMessages.UserId)
    {
        var message = MessageJson(chatId, messageId, text, date, fromId);
        message["edit_date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Update("edited_message", message);
    }

    public static string ChatMember(long chatId, long userId, string oldStatus, string newStatus)
    {
        JsonObject Member(string status)
        {
            var member = new JsonObject
            {
                ["status"] = status,
                ["user"] = new JsonObject { ["id"] = userId, ["is_bot"] = false, ["first_name"] = "K" }
            };
            if (status == "kicked")
            {
                member["until_date"] = 0;
            }

            return member;
        }

        return Update("chat_member", new JsonObject
        {
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "supergroup", ["title"] = "Чат" },
            ["from"] = new JsonObject { ["id"] = TestMessages.AdminId, ["is_bot"] = false, ["first_name"] = "Admin" },
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["old_chat_member"] = Member(oldStatus),
            ["new_chat_member"] = Member(newStatus)
        });
    }

    private static JsonObject MessageJson(long chatId, int messageId, string text, DateTimeOffset? date, long fromId)
    {
        return new()
        {
            ["message_id"] = messageId,
            ["date"] = (date ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds(),
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = chatId > 0 ? "private" : "supergroup", ["title"] = "Чат" },
            ["from"] = new JsonObject { ["id"] = fromId, ["is_bot"] = false, ["first_name"] = $"U{fromId}" },
            ["text"] = text
        };
    }

    private static string Update(string kind, JsonObject payload)
    {
        return new JsonObject
        {
            ["update_id"] = Interlocked.Increment(ref _nextUpdateId),
            [kind] = payload
        }.ToJsonString();
    }
}

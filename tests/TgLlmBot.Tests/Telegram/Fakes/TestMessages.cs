using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.Tests.Telegram.Fakes;

/// <summary>
///     Сообщения Telegram для тестов.
/// </summary>
internal static class TestMessages
{
    public const long UserId = 5;

    public const long AdminId = 7;

    private static int _nextMessageId = 100;

    public static Message Text(string? text, long chatId = BotHarness.GroupChatId, long fromId = UserId)
    {
        return new()
        {
            Id = Interlocked.Increment(ref _nextMessageId),
            Date = DateTime.UtcNow,
            Chat = new()
            {
                Id = chatId,
                Type = chatId > 0 ? ChatType.Private : ChatType.Supergroup,
                Title = chatId > 0 ? null : "Чат"
            },
            From = User(fromId),
            Text = text
        };
    }

    public static User User(long id, string? username = null, bool isBot = false)
    {
        return new()
        {
            Id = id,
            IsBot = isBot,
            FirstName = $"U{id}",
            Username = username ?? $"user_{id}"
        };
    }

    /// <summary>
    ///     Делает сообщение реплаем на сообщение указанного автора.
    /// </summary>
    public static Message ReplyTo(this Message message, User author)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(author);
        message.ReplyToMessage = Text("исходное сообщение", message.Chat.Id, author.Id);
        message.ReplyToMessage.From = author;
        return message;
    }
}

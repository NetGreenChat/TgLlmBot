using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Tests.Llm;

/// <summary>
///     Сообщения истории для тестов транскрипта.
/// </summary>
internal static class TranscriptTestData
{
    public const long ChatId = -1001234567890;

    public const long BotId = 123456789;

    public static readonly DateTime BaseDate = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    public static DbChatMessage User(int messageId, long userId, string firstName, string? text, int minute, int? replyTo = null, int? threadId = null)
    {
        return new(
            messageId,
            ChatId,
            threadId,
            replyTo,
            null,
            BaseDate.AddMinutes(minute),
            userId,
            firstName.ToLowerInvariant(),
            firstName,
            null,
            text,
            null,
            false,
            null,
            DbCustomPromptScope.None,
            null);
    }

    public static DbChatMessage Bot(
        int messageId,
        string text,
        int minute,
        int? replyTo = null,
        DbCustomPromptScope scope = DbCustomPromptScope.None,
        long? scopeUserId = null)
    {
        return new(
            messageId,
            ChatId,
            null,
            replyTo,
            null,
            BaseDate.AddMinutes(minute),
            BotId,
            "alpha_test_bot",
            "Альфа",
            null,
            text,
            null,
            true,
            null,
            scope,
            scopeUserId);
    }

    /// <summary>
    ///     Эфемерное сообщение бота: id всегда 0, видно только одному участнику.
    /// </summary>
    public static DbChatMessage Ephemeral(string caption, int minute, long receiverUserId, int? replyTo = null)
    {
        var message = new DbChatMessage(
            0,
            ChatId,
            null,
            replyTo,
            null,
            BaseDate.AddMinutes(minute),
            BotId,
            "alpha_test_bot",
            "Альфа",
            null,
            null,
            caption,
            true,
            null,
            DbCustomPromptScope.None,
            null)
        {
            EphemeralMessageId = 7,
            EphemeralReceiverUserId = receiverUserId
        };
        message.Media.Add(new()
        {
            Order = 1,
            Kind = DbMediaKind.Photo,
            FileUniqueId = "stop",
            DownloadFileId = "stop",
            Status = DbMediaRecognitionStatus.Pending
        });
        return message;
    }
}

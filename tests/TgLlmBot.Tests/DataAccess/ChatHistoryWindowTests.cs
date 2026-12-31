using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Tests.Llm;

namespace TgLlmBot.Tests.DataAccess;

public class ChatHistoryWindowTests
{
    private const long ChatId = TranscriptTestData.ChatId;

    [Theory]
    [InlineData(20, 1000)]
    [InlineData(400, 300)]
    [InlineData(3000, 60)]
    public void Select_GrowsWindowInsteadOfSlidingIt(int textLength, int messagesCount)
    {
        var window = new ChatHistoryWindow();
        var chat = new List<DbChatMessage>();
        var starts = new List<Guid>();
        for (var i = 1; i <= messagesCount; i++)
        {
            chat.Add(Message(i, textLength));

            var selected = Select(window, chat);

            // Окно - всегда непрерывный хвост чата, не короче минимума и не длиннее максимума
            Assert.Same(chat[^1], selected[^1]);
            Assert.Same(chat[^selected.Length], selected[0]);
            Assert.InRange(selected.Length, Math.Min(chat.Count, MinimumLength(textLength)), MaximumLength(textLength));
            if (starts.Count is 0 || starts[^1] != selected[0].Id)
            {
                starts.Add(selected[0].Id);
            }
        }

        // Начало переезжает раз в (максимум - минимум) сообщений, а не с каждым новым
        var step = MaximumLength(textLength) - MinimumLength(textLength);
        var expectedMoves = Math.Max(0, messagesCount - MaximumLength(textLength) + step - 1) / step;
        Assert.InRange(starts.Count - 1, 1, expectedMoves + 1);
        // И только вперёд
        Assert.Equal(starts.Distinct().Count(), starts.Count);
    }

    [Fact]
    public void Select_KeepsWholeHistoryWhileItFitsIntoMinimum()
    {
        var window = new ChatHistoryWindow();
        var chat = Enumerable.Range(1, ChatHistoryWindow.MinMessages).Select(static i => Message(i, 10)).ToList();

        Assert.Equal(ChatHistoryWindow.MinMessages, Select(window, chat).Length);
        Assert.Empty(Select(window, []));
    }

    [Fact]
    public void Select_CountsAttachmentDescriptionsAsText()
    {
        var chat = Enumerable.Range(1, 100).Select(static i => Message(i, 0)).ToList();
        foreach (var message in chat)
        {
            message.Media.Add(new()
            {
                Order = 1,
                Kind = DbMediaKind.Photo,
                FileUniqueId = "p",
                Status = DbMediaRecognitionStatus.Ready,
                ShortDescription = new('о', 1000)
            });
        }

        Assert.Equal(ChatHistoryWindow.MinChars / 1000, Select(new(), chat).Length);
    }

    [Fact]
    public void Select_AlwaysKeepsLastMessageEvenIfItAloneExceedsBudget()
    {
        List<DbChatMessage> chat = [Message(1, 10), Message(2, ChatHistoryWindow.MaxChars + 1)];

        Assert.Same(chat[1], Assert.Single(Select(new(), chat)));
    }

    [Fact]
    public void Select_AnswersAndDescriptionsHaveTheirOwnStart()
    {
        var window = new ChatHistoryWindow();
        var chat = Enumerable.Range(1, 1000).Select(static i => Message(i, 10)).ToList();
        var answer = Select(window, chat);

        // Описатель отстал и разбирает старое вложение: его окно начинается раньше
        var described = window.Select(ChatId, ChatHistoryPurpose.MediaDescription, chat.Take(500).ToArray());

        Assert.Equal(301, described[0].MessageId);
        // На окно ответов это не повлияло
        chat.Add(Message(1001, 10));
        Assert.Same(answer[0], Select(window, chat)[0]);
    }

    [Fact]
    public void Select_StartsAnewWhenItsFirstMessageIsGone()
    {
        var window = new ChatHistoryWindow();
        var chat = Enumerable.Range(1, 250).Select(static i => Message(i, 10)).ToList();
        var start = Select(window, chat)[0];

        chat.Remove(start);

        Assert.Equal(ChatHistoryWindow.MinMessages, Select(window, chat).Length);
    }

    private static DbChatMessage[] Select(ChatHistoryWindow window, List<DbChatMessage> chat)
    {
        return window.Select(ChatId, ChatHistoryPurpose.Answer, chat.ToArray());
    }

    private static int MinimumLength(int textLength)
    {
        return Math.Min(ChatHistoryWindow.MinMessages, ChatHistoryWindow.MinChars / textLength);
    }

    private static int MaximumLength(int textLength)
    {
        return Math.Min(ChatHistoryWindow.MaxMessages, ChatHistoryWindow.MaxChars / textLength);
    }

    private static DbChatMessage Message(int messageId, int textLength)
    {
        var message = TranscriptTestData.User(messageId, 1001, "Иван", new('а', textLength), messageId);
        message.Id = Guid.NewGuid();
        return message;
    }
}

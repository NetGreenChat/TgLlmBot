using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Addressing;

namespace TgLlmBot.Tests.Telegram;

public class BotAddressingTests
{
    private const string BotName = "Альфа";

    private static readonly User Self = new()
    {
        Id = 999,
        IsBot = true,
        FirstName = "Bot",
        Username = "TestBot"
    };

    [Theory]
    [InlineData("Альфа", true)]
    [InlineData("Альфа, привет", true)]
    [InlineData("альфа привет", true)]
    [InlineData("АЛЬФА? ты тут", true)]
    [InlineData("Альфа!", true)]
    [InlineData("  Альфа: что это", true)]
    [InlineData("Альфа - привет", true)]
    [InlineData("Альфа\nпривет", true)]
    [InlineData("Альфа—привет", true)]
    [InlineData("Альфа-", true)]
    [InlineData("Альфа- привет", true)]
    [InlineData("Альфа😀", true)]
    [InlineData("Альфа-банк опять упал", false)]
    [InlineData("альфа-версия вышла", false)]
    [InlineData("Альфа‑банк", false)]
    [InlineData("альфач", false)]
    [InlineData("Альфа2 вышла", false)]
    [InlineData("Альфа_бот", false)]
    [InlineData("Привет, Альфа", false)]
    [InlineData("Альф", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void StartsWithBotName_RequiresWordBoundary(string? text, bool expected)
    {
        Assert.Equal(expected, BotAddressing.StartsWithBotName(text, BotName));
    }

    [Theory]
    [InlineData("Привет @TestBot, как дела", 7, 8, true)]
    [InlineData("@testbot что скажешь", 0, 8, true)]
    [InlineData("Привет @OtherBot", 7, 9, false)]
    [InlineData("Привет @TestBot2", 7, 9, false)]
    [InlineData("Привет @TestBot", 7, 100, false)]
    [InlineData("Привет @TestBot", -1, 8, false)]
    public void MentionsBot_RecognizesMentionEntity(string text, int offset, int length, bool expected)
    {
        MessageEntity[] entities = [new() { Type = MessageEntityType.Mention, Offset = offset, Length = length }];

        Assert.Equal(expected, BotAddressing.MentionsBot(text, entities, Self));
    }

    [Fact]
    public void MentionsBot_IgnoresTextWithoutEntities()
    {
        Assert.False(BotAddressing.MentionsBot("Привет @TestBot", null, Self));
        Assert.False(BotAddressing.MentionsBot("Привет @TestBot", [], Self));
    }

    [Fact]
    public void MentionsBot_RecognizesTextMentionOfBotAccount()
    {
        MessageEntity[] toBot = [new() { Type = MessageEntityType.TextMention, Offset = 0, Length = 3, User = Self }];
        MessageEntity[] toUser = [new() { Type = MessageEntityType.TextMention, Offset = 0, Length = 3, User = new() { Id = 1, FirstName = "U" } }];

        Assert.True(BotAddressing.MentionsBot("Бот, привет", toBot, Self));
        Assert.False(BotAddressing.MentionsBot("Бот, привет", toUser, Self));
    }

    [Fact]
    public void IsAddressedToBot_PrivateChat_AlwaysTrue()
    {
        var message = CreateMessage(ChatType.Private, "что угодно");

        Assert.True(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Fact]
    public void IsAddressedToBot_Channel_AlwaysFalse()
    {
        var message = CreateMessage(ChatType.Channel, "Альфа, привет");

        Assert.False(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Theory]
    [InlineData("Альфа, привет", true)]
    [InlineData("Альфа-банк опять упал", false)]
    [InlineData("просто болтаем", false)]
    public void IsAddressedToBot_Group_ByName(string text, bool expected)
    {
        var message = CreateMessage(ChatType.Supergroup, text);

        Assert.Equal(expected, BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Fact]
    public void IsAddressedToBot_Group_ByCaptionOfDocument()
    {
        var message = CreateMessage(ChatType.Supergroup, null);
        message.Caption = "Альфа, что в файле?";
        message.Document = new() { FileId = "doc", FileUniqueId = "doc-u", FileName = "report.pdf" };

        Assert.True(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Fact]
    public void IsAddressedToBot_Group_ByMentionInCaption()
    {
        var message = CreateMessage(ChatType.Supergroup, null);
        message.Caption = "глянь @TestBot";
        message.CaptionEntities = [new() { Type = MessageEntityType.Mention, Offset = 6, Length = 8 }];

        Assert.True(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Fact]
    public void IsAddressedToBot_Group_ByReplyToBot()
    {
        var message = CreateMessage(ChatType.Supergroup, "а подробнее?");
        message.ReplyToMessage = CreateMessage(ChatType.Supergroup, "ответ бота");
        message.ReplyToMessage.From = Self;

        Assert.True(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    [Fact]
    public void IsAddressedToBot_Group_ImplicitReplyToForumTopicCreation_IsNotAddressing()
    {
        var message = CreateMessage(ChatType.Supergroup, "просто сообщение в теме");
        message.IsTopicMessage = true;
        message.MessageThreadId = 42;
        message.ReplyToMessage = CreateMessage(ChatType.Supergroup, null);
        message.ReplyToMessage.Id = 42;
        message.ReplyToMessage.From = Self;
        message.ReplyToMessage.ForumTopicCreated = new() { Name = "Тема", IconColor = 0 };

        Assert.False(BotAddressing.IsAddressedToBot(message, Self, BotName));
    }

    private static Message CreateMessage(ChatType chatType, string? text)
    {
        return new()
        {
            Id = 10,
            Date = DateTime.UtcNow,
            Chat = new() { Id = chatType is ChatType.Private ? 555 : -1001, Type = chatType },
            From = new() { Id = 1, FirstName = "User" },
            Text = text
        };
    }
}

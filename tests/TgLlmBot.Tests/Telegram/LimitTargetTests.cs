using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.Shared.Limits;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public class LimitTargetTests
{
    [Fact]
    public void ReplyToRegularUser_IsTarget()
    {
        var command = TestMessages.Text("!set_limit 5", fromId: TestMessages.AdminId).ReplyTo(TestMessages.User(42));

        Assert.True(LimitTarget.TryGetTarget(command, out var target));
        Assert.Equal(42, target.Id);
    }

    [Fact]
    public void CommandWithoutReply_HasNoTarget()
    {
        Assert.False(LimitTarget.TryGetTarget(TestMessages.Text("!set_limit 5"), out _));
    }

    [Fact]
    public void ImplicitReplyToForumTopicCreation_HasNoTarget()
    {
        var command = TestMessages.Text("!set_limit 5").ReplyTo(TestMessages.User(42));
        command.IsTopicMessage = true;
        command.MessageThreadId = command.ReplyToMessage!.Id;
        command.ReplyToMessage.Text = null;
        command.ReplyToMessage.ForumTopicCreated = new() { Name = "Тема", IconColor = 0 };

        Assert.False(LimitTarget.TryGetTarget(command, out _));
    }

    [Theory]
    [InlineData(777000, false)]
    [InlineData(1087968824, true)]
    [InlineData(136817688, true)]
    [InlineData(999, true)]
    public void ServiceAccountsAndBots_AreNotTargets(long authorId, bool isBot)
    {
        var command = TestMessages.Text("!set_limit 5").ReplyTo(TestMessages.User(authorId, isBot: isBot));

        Assert.False(LimitTarget.TryGetTarget(command, out _));
    }

    [Fact]
    public void MessageOnBehalfOfChannel_IsNotTarget()
    {
        var command = TestMessages.Text("!set_limit 5").ReplyTo(TestMessages.User(42));
        command.ReplyToMessage!.SenderChat = new() { Id = -1009999, Type = ChatType.Channel, Title = "Канал" };

        Assert.False(LimitTarget.TryGetTarget(command, out _));
    }

    [Fact]
    public void Describe_PrefersUsername()
    {
        Assert.Equal("@vasya", LimitTarget.Describe(TestMessages.User(1, "vasya")));
        Assert.Equal("Вася Пупкин", LimitTarget.Describe(new() { Id = 1, FirstName = "Вася", LastName = "Пупкин" }));
    }
}

using System.Diagnostics;
using System.Net;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

/// <summary>
///     Приём апдейтов целиком: настоящий цикл <c>getUpdates</c> Telegram.Bot поверх фейкового Bot API.
/// </summary>
public class TelegramPollingTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task PollingErrors_ArePausedForTwoSecondsInsteadOfHotLoop()
    {
        using var bot = new BotHarness();
        bot.Api.Override = static (method, _) => method == "getUpdates"
            ? (HttpStatusCode.BadGateway, "<html>Bad Gateway</html>")
            : null;
        var clock = Stopwatch.StartNew();

        bot.StartReceiving();
        await Task.Delay(TimeSpan.FromSeconds(3.2), TestContext.Current.CancellationToken);

        var requests = bot.Api.CallsOf("getUpdates");
        // Без паузы за то же время уходило около 30 тысяч запросов (аудит: 18-24 тысячи за 2 с)
        Assert.InRange(requests.Length, 2, 3);
        Assert.True(requests[1].At - requests[0].At >= TimeSpan.FromSeconds(1.9), $"gap {requests[1].At - requests[0].At}");
        Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task ApplicationStopping_UnsubscribesAndStopsPolling()
    {
        using var bot = new BotHarness();
        bot.StartReceiving();
        await WaitUntilAsync(() => bot.Api.CallsOf("getUpdates").Length >= 3);

        bot.Lifetime.StopApplication();
        // Запрос, который уже был в полёте, отменяется - новых быть не должно
        await Task.Delay(200, TestContext.Current.CancellationToken);
        var afterStop = bot.Api.CallsOf("getUpdates").Length;
        bot.Api.EnqueueUpdates(TestUpdates.Message(BotHarness.GroupChatId, 1, "Альфа, привет"));
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        Assert.Equal(afterStop, bot.Api.CallsOf("getUpdates").Length);
        Assert.Empty(bot.Storage.Stored);
    }

    [Fact]
    public async Task ApplicationStopping_DuringErrorPause_StopsPollingAtOnce()
    {
        using var bot = new BotHarness();
        bot.Api.Override = static (method, _) => method == "getUpdates"
            ? (HttpStatusCode.Conflict, """{"ok":false,"error_code":409,"description":"Conflict: terminated by other getUpdates request"}""")
            : null;
        bot.StartReceiving();
        await WaitUntilAsync(() => bot.Api.CallsOf("getUpdates").Length >= 1);

        bot.Lifetime.StopApplication();
        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);

        Assert.Single(bot.Api.CallsOf("getUpdates"));
    }

    [Fact]
    public async Task FreshMessage_IsAnswered()
    {
        using var bot = new BotHarness();
        bot.Api.EnqueueUpdates(TestUpdates.Message(BotHarness.GroupChatId, 10, "!ping"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.SentTexts.Length > 0);

        Assert.Equal(["Pong"], bot.SentTexts);
    }

    [Fact]
    public async Task EditedMessage_IsStoredButNeitherCommandNorLlmRuns()
    {
        using var bot = new BotHarness();
        bot.Api.EnqueueUpdates(
            TestUpdates.EditedMessage(BotHarness.GroupChatId, 10, "!ping"),
            TestUpdates.EditedMessage(BotHarness.GroupChatId, 11, "Альфа, а теперь?"),
            TestUpdates.Message(BotHarness.GroupChatId, 12, "маркер"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.Storage.Stored.Count == 3);

        Assert.Equal([10, 11, 12], bot.Storage.Stored.Select(static x => x.MessageId));
        Assert.Equal("!ping", bot.Storage.Stored.First().Text);
        Assert.Empty(bot.SentTexts);
        Assert.Empty(bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task MessageFromBeforeStart_IsStoredButNotAnswered()
    {
        var startedAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using var bot = new BotHarness(startedAt);
        bot.Api.EnqueueUpdates(
            TestUpdates.Message(BotHarness.GroupChatId, 10, "!ping", startedAt.AddMinutes(-30)),
            TestUpdates.Message(BotHarness.GroupChatId, 11, "Альфа, ты тут?", startedAt.AddMinutes(-30)),
            TestUpdates.Message(BotHarness.GroupChatId, 12, "!ping", startedAt));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.SentTexts.Length > 0);

        Assert.Equal([10, 11, 12], bot.Storage.Stored.Where(static x => x.From?.Id == TestMessages.UserId).Select(static x => x.MessageId));
        // Ответ только на свежий !ping
        Assert.Equal(["Pong"], bot.SentTexts);
        Assert.Empty(bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task MessageFromForeignChat_IsNotStored()
    {
        using var bot = new BotHarness();
        bot.Api.EnqueueUpdates(
            TestUpdates.Message(BotHarness.ForeignChatId, 10, "!ping"),
            TestUpdates.Message(BotHarness.GroupChatId, 11, "маркер"));

        bot.StartReceiving();
        await WaitUntilAsync(() => !bot.Storage.Stored.IsEmpty);

        Assert.Equal([11], bot.Storage.Stored.Select(static x => x.MessageId));
        Assert.Empty(bot.SentTexts);
    }

    [Fact]
    public async Task ChatMemberUpdates_OnlyFromAllowedChats()
    {
        using var bot = new BotHarness();
        bot.Api.EnqueueUpdates(
            TestUpdates.ChatMember(BotHarness.ForeignChatId, 42, "member", "kicked"),
            TestUpdates.ChatMember(BotHarness.GroupChatId, 43, "member", "kicked"),
            TestUpdates.ChatMember(BotHarness.GroupChatId, 44, "kicked", "member"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.KickedUsers.Calls.Count == 2);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal([$"Store({BotHarness.GroupChatId}, 43)", $"Remove({BotHarness.GroupChatId}, 44)"], bot.KickedUsers.Calls);
    }

    [Fact]
    public async Task FailingChatMemberUpdate_DoesNotStopPolling()
    {
        using var bot = new BotHarness();
        bot.KickedUsers.FailWith = new OperationCanceledException("database timeout");
        bot.Api.EnqueueUpdates(TestUpdates.ChatMember(BotHarness.GroupChatId, 43, "member", "kicked"));
        bot.Api.EnqueueUpdates(TestUpdates.Message(BotHarness.GroupChatId, 10, "!ping"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.SentTexts.Length > 0);

        Assert.Equal(["Pong"], bot.SentTexts);
    }

    [Fact]
    public async Task CancellationInsideMessageHandling_DoesNotStopPolling()
    {
        using var bot = new BotHarness();
        // Таймаут HttpClient или БД приходит как OperationCanceledException - раньше такой
        // выход из обработчика молча останавливал цикл приёма
        bot.Storage.FailWith = new TaskCanceledException("database timeout");
        bot.Storage.FailOnce = true;
        bot.Api.EnqueueUpdates(TestUpdates.Message(BotHarness.GroupChatId, 10, "!ping"));
        bot.Api.EnqueueUpdates(TestUpdates.Message(BotHarness.GroupChatId, 11, "!ping"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.SentTexts.Length > 0);

        Assert.Equal([11], bot.Storage.Stored.Where(static x => x.From?.Id == TestMessages.UserId).Select(static x => x.MessageId));
        Assert.Equal(["Pong"], bot.SentTexts);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > WaitTimeout)
            {
                throw new TimeoutException("Condition was not met in time");
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}

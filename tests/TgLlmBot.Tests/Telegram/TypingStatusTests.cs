using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.BackgroundServices;
using TgLlmBot.Services.Telegram.TypingStatus;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public sealed class TypingStatusTests : IAsyncDisposable
{
    private const long ChatId = BotHarness.GroupChatId;

    private readonly FakeBotApi _api = new();
    private readonly DefaultTypingStatusQueues _queues = new(new(new HashSet<long> { ChatId }));
    private readonly TypingStatusService _service;
    private readonly ManualTimeProvider _time = new();
    private readonly TypingStatusBackgroundService _worker;

    public TypingStatusTests()
    {
        _service = new(_queues, NullLogger<TypingStatusService>.Instance);
        _worker = new(_queues, _api.CreateClient(), _time, NullLogger<TypingStatusBackgroundService>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _worker.StopAsync(CancellationToken.None);
        _worker.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task ForumTopicMessage_TypesInSameTopic()
    {
        await _worker.StartAsync(TestContext.Current.CancellationToken);

        using (_service.StartTyping(TopicMessage(77)))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 1);
        }

        var call = Assert.Single(_api.CallsOf("sendChatAction"));
        Assert.Equal(ChatId, FakeBotApi.GetLong(call.Body, "chat_id"));
        Assert.Equal(77, FakeBotApi.GetLong(call.Body, "message_thread_id"));
    }

    [Fact]
    public async Task ReplyThreadOfRegularChat_IsNotSentAsTopic()
    {
        await _worker.StartAsync(TestContext.Current.CancellationToken);
        var message = TopicMessage(77);
        message.IsTopicMessage = false;

        using (_service.StartTyping(message))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 1);
        }

        Assert.Null(Assert.Single(_api.CallsOf("sendChatAction")).Body["message_thread_id"]);
    }

    [Fact]
    public async Task Typing_IsRenewedOnEveryTick()
    {
        await _worker.StartAsync(TestContext.Current.CancellationToken);

        using (_service.StartTyping(ChatId))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 1);
            _time.Tick();
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 2);
        }

        await WaitUntilAsync(() => _time.ActiveTimers == 0);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, 403, "Forbidden: bot was kicked from the supergroup chat")]
    [InlineData(HttpStatusCode.BadRequest, 400, "Bad Request: message thread not found")]
    public async Task RejectionByTelegram_StopsTypingLoop(HttpStatusCode status, int errorCode, string description)
    {
        _api.Override = (method, _) => method == "sendChatAction"
            ? (status, $$"""{"ok":false,"error_code":{{errorCode}},"description":"{{description}}"}""")
            : null;
        await _worker.StartAsync(TestContext.Current.CancellationToken);

        using (_service.StartTyping(ChatId))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 1);
            // Цикл закончился сам: его таймер освобождён, тикать больше нечему
            await WaitUntilAsync(() => _time.ActiveTimers == 0);
            _time.Tick();
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        Assert.Single(_api.CallsOf("sendChatAction"));
    }

    [Fact]
    public async Task TransientFailure_KeepsTyping()
    {
        _api.Override = static (method, _) => method == "sendChatAction"
            ? (HttpStatusCode.BadGateway, "<html>Bad Gateway</html>")
            : null;
        await _worker.StartAsync(TestContext.Current.CancellationToken);

        using (_service.StartTyping(ChatId))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 1);
            _time.Tick();
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 2);
        }
    }

    [Fact]
    public async Task TopicsOfOneChat_HaveIndependentIndicators()
    {
        await _worker.StartAsync(TestContext.Current.CancellationToken);

        var first = _service.StartTyping(ChatId, 1);
        using (_service.StartTyping(ChatId, 2))
        {
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 2);
            first.Stop();
            await WaitUntilAsync(() => _time.ActiveTimers == 1);
            _time.Tick();
            await WaitUntilAsync(() => _api.CallsOf("sendChatAction").Length == 3);
        }

        Assert.Equal(2, FakeBotApi.GetLong(_api.CallsOf("sendChatAction")[2].Body, "message_thread_id"));
    }

    [Fact]
    public async Task Scope_DisposeStopsOnceEvenAfterStop()
    {
        using (var scope = _service.StartTyping(ChatId))
        {
            scope.Stop();
        }

        var reader = _queues.Readers[ChatId];
        Assert.True(reader.TryRead(out var start));
        Assert.True(reader.TryRead(out var stop));
        Assert.False(reader.TryRead(out _));
        Assert.True(start.IsTyping);
        Assert.False(stop.IsTyping);
        Assert.Equal(start.RequestId, stop.RequestId);
        await Task.CompletedTask;
    }

    [Fact]
    public void StopAfterQueuesCompleted_IsNotAWarning()
    {
        var logger = new RecordingLogger<TypingStatusService>();
        var service = new TypingStatusService(_queues, logger);
        var scope = service.StartTyping(ChatId);

        _queues.Complete();
        scope.Stop();

        Assert.DoesNotContain(logger.Entries, static x => x.Level >= LogLevel.Warning);
        Assert.Contains(logger.Entries, static x => x.Level == LogLevel.Debug);
    }

    [Fact]
    public void UnknownChat_IsAWarning()
    {
        var logger = new RecordingLogger<TypingStatusService>();
        var service = new TypingStatusService(_queues, logger);

        service.StartTyping(BotHarness.ForeignChatId).Stop();

        Assert.Equal(2, logger.Entries.Count(static x => x.Level == LogLevel.Warning));
    }

    private static Message TopicMessage(int threadId)
    {
        return new()
        {
            Id = 10,
            Date = DateTime.UtcNow,
            Chat = new() { Id = ChatId, Type = ChatType.Supergroup, Title = "Форум", IsForum = true },
            IsTopicMessage = true,
            MessageThreadId = threadId,
            Text = "Альфа, привет"
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException("Condition was not met in time");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}

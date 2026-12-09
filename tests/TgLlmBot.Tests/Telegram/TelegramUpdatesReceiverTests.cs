using System.Diagnostics;
using System.Text.Json;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Services.Telegram.RequestHandler;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public class TelegramUpdatesReceiverTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task DispatchUpdate_SendsMessagesAndEditsToMessageHandler()
    {
        var handler = new RecordingRequestHandler();

        await TelegramUpdatesReceiver.DispatchUpdateAsync(handler, Parse(TestUpdates.Message(BotHarness.GroupChatId, 10, "привет")));
        await TelegramUpdatesReceiver.DispatchUpdateAsync(handler, Parse(TestUpdates.EditedMessage(BotHarness.GroupChatId, 10, "привет!")));

        Assert.Equal([(10, UpdateType.Message), (10, UpdateType.EditedMessage)], handler.Messages);
        Assert.Empty(handler.Updates);
    }

    [Fact]
    public async Task DispatchUpdate_SendsUpdatesWithoutMessageToUpdateHandler()
    {
        var handler = new RecordingRequestHandler();

        await TelegramUpdatesReceiver.DispatchUpdateAsync(handler, Parse(TestUpdates.ChatMember(BotHarness.GroupChatId, 42, "member", "kicked")));

        var update = Assert.Single(handler.Updates);
        Assert.Equal(UpdateType.ChatMember, update.Type);
        Assert.Empty(handler.Messages);
    }

    [Fact]
    public async Task FirstBatchAfterStart_DeliversBothMessagesAndChatMemberUpdates()
    {
        // Приём запускается самой подпиской на событие клиента. Пока подписок было две, первый
        // getUpdates мог вернуться до второй, и сообщение уходило в обработчик прочих апдейтов
        using var bot = new BotHarness();
        bot.Api.EnqueueUpdates(
            TestUpdates.ChatMember(BotHarness.GroupChatId, 43, "member", "kicked"),
            TestUpdates.Message(BotHarness.GroupChatId, 10, "!ping"));

        bot.StartReceiving();
        await WaitUntilAsync(() => bot.SentTexts.Length > 0 && !bot.KickedUsers.Calls.IsEmpty);

        Assert.Equal(["Pong"], bot.SentTexts);
        Assert.Equal([$"Store({BotHarness.GroupChatId}, 43)"], bot.KickedUsers.Calls);
        Assert.Equal([10], bot.Storage.Stored.Where(static x => x.From?.Id == TestMessages.UserId).Select(static x => x.MessageId));
    }

    private static Update Parse(string json)
    {
        return JsonSerializer.Deserialize<Update>(json, JsonBotAPI.Options)!;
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

    private sealed class RecordingRequestHandler : ITelegramRequestHandler
    {
        public List<(int MessageId, UpdateType Type)> Messages { get; } = [];

        public List<Update> Updates { get; } = [];

        public Task OnMessageAsync(Message message, UpdateType type)
        {
            Messages.Add((message.MessageId, type));
            return Task.CompletedTask;
        }

        public Task OnErrorAsync(Exception exception, HandleErrorSource source)
        {
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(Update update)
        {
            Updates.Add(update);
            return Task.CompletedTask;
        }
    }
}

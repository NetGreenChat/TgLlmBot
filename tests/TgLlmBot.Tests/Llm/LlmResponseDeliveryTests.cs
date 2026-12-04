using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.ChatWithLlm;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.Markdown;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class LlmResponseDeliveryTests
{
    private const int UserMessageId = 700;

    private static readonly User Self = new()
    {
        Id = FakeTelegramApi.BotId,
        IsBot = true,
        FirstName = "Альфа",
        Username = "alpha_test_bot"
    };

    [Fact]
    public async Task DeliverAnswer_ChainsPartsAsReplies()
    {
        using var telegram = new FakeTelegramApi();
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, ["часть 1", "часть 2", "часть 3"]);
        var progress = new LlmDeliveryProgress();

        await delivery.DeliverAnswerAsync(Command(), "ответ", AppliedCustomPrompt.None, progress, TestContext.Current.CancellationToken);

        var sent = telegram.Sent.ToArray();
        Assert.Equal(["часть 1", "часть 2", "часть 3"], sent.Select(static x => x.Text));
        Assert.All(sent, static x => Assert.Equal("MarkdownV2", x.ParseMode));
        Assert.Equal(UserMessageId, sent[0].ReplyToMessageId);
        Assert.Equal(sent[0].ResultMessageId, sent[1].ReplyToMessageId);
        Assert.Equal(sent[1].ResultMessageId, sent[2].ReplyToMessageId);
        Assert.Equal(3, progress.SentMessages);
        Assert.Equal(3, storage.Stored.Count);
    }

    [Fact]
    public async Task DeliverAnswer_SendsOnlyRemainingPartsAsPlainTextWhenPartIsRejected()
    {
        using var telegram = new FakeTelegramApi
        {
            Fail = static call => call is { ParseMode: "MarkdownV2", Text: "часть\\. 2 *жирная*" }
                ? "Bad Request: can't parse entities: Character '.' is reserved and must be escaped with the preceding '\\'"
                : null
        };
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, ["часть 1", "часть\\. 2 *жирная*", "часть 3"]);
        var progress = new LlmDeliveryProgress();

        await delivery.DeliverAnswerAsync(Command(), "ответ", AppliedCustomPrompt.None, progress, TestContext.Current.CancellationToken);

        var sent = telegram.Sent.ToArray();
        Assert.Equal(2, sent.Length);
        Assert.Equal("часть 1", sent[0].Text);
        Assert.Null(sent[1].ParseMode);
        Assert.Equal("часть. 2 жирная" + Environment.NewLine + Environment.NewLine + "часть 3", sent[1].Text);
        // Фолбэк продолжает цепочку реплаев, а не начинает ответ заново
        Assert.Equal(sent[0].ResultMessageId, sent[1].ReplyToMessageId);
        Assert.Equal(2, progress.SentMessages);
    }

    [Fact]
    public async Task DeliverAnswer_SplitsPlainFallbackIntoTelegramSizedMessages()
    {
        var longPart = string.Join(' ', Enumerable.Repeat("слово", 700));
        using var telegram = new FakeTelegramApi
        {
            Fail = static call => call.ParseMode == "MarkdownV2" && call.Text!.Length > 3000 ? "Bad Request: message is too long" : null
        };
        var delivery = CreateDelivery(telegram, new(), ["короткая часть", longPart, longPart]);
        var progress = new LlmDeliveryProgress();

        await delivery.DeliverAnswerAsync(Command(), "ответ", AppliedCustomPrompt.None, progress, TestContext.Current.CancellationToken);

        var sent = telegram.Sent.ToArray();
        Assert.Equal("короткая часть", sent[0].Text);
        var fallback = sent.Skip(1).ToArray();
        Assert.True(fallback.Length >= 2);
        Assert.All(fallback, static x => Assert.InRange(x.Text!.Length, 1, TelegramPlainText.MessageMaxLength));
        Assert.All(fallback, static x => Assert.Null(x.ParseMode));
        // Обе оставшиеся части целиком, слово в слово
        Assert.Equal(1400, fallback.Sum(static x => x.Text!.Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length));
        Assert.Single(sent, static x => x.Text == "короткая часть");
    }

    [Fact]
    public async Task DeliverAnswer_DropsAnswerSilentlyWhenRepliedMessageWasDeleted()
    {
        using var telegram = new FakeTelegramApi
        {
            Fail = static call => call.ReplyToMessageId == UserMessageId ? "Bad Request: message to be replied not found" : null
        };
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, ["часть 1", "часть 2"]);
        var progress = new LlmDeliveryProgress();

        await delivery.DeliverAnswerAsync(Command(), "ответ", AppliedCustomPrompt.None, progress, TestContext.Current.CancellationToken);

        // Ни фолбэка, ни сообщения об ошибке: одна попытка - и тишина
        Assert.Single(telegram.Calls);
        Assert.False(progress.Delivered);
        Assert.Empty(storage.Stored);
    }

    [Fact]
    public async Task SendError_DropsSilentlyWhenRepliedMessageWasDeleted()
    {
        using var telegram = new FakeTelegramApi
        {
            Fail = static _ => "Bad Request: message to be replied not found"
        };
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, []);

        await delivery.SendErrorAsync(Command(), "Response status code does not indicate success: 500", TestContext.Current.CancellationToken);

        Assert.Single(telegram.Calls);
        Assert.Empty(storage.Stored);
    }

    [Fact]
    public async Task DeliverAnswer_DoesNotResendWhenStoringFails()
    {
        using var telegram = new FakeTelegramApi();
        var storage = new FakeMessageStorage
        {
            FailStore = static _ => new InvalidOperationException("Failed to connect to 10.0.0.5:5432")
        };
        var delivery = CreateDelivery(telegram, storage, ["часть 1", "часть 2"]);
        var progress = new LlmDeliveryProgress();

        await delivery.DeliverAnswerAsync(Command(), "ответ", AppliedCustomPrompt.None, progress, TestContext.Current.CancellationToken);

        Assert.Equal(["часть 1", "часть 2"], telegram.Calls.Select(static x => x.Text));
        Assert.Equal(2, progress.SentMessages);
    }

    [Fact]
    public async Task DeliverAnswer_PassesThreadIdOnlyForForumTopics()
    {
        using var telegram = new FakeTelegramApi();
        var delivery = CreateDelivery(telegram, new(), ["часть 1", "часть 2"]);

        await delivery.DeliverAnswerAsync(Command(threadId: 640, isTopic: true), "ответ", AppliedCustomPrompt.None, new(), TestContext.Current.CancellationToken);
        await delivery.DeliverAnswerAsync(Command(threadId: 640, isTopic: false), "ответ", AppliedCustomPrompt.None, new(), TestContext.Current.CancellationToken);

        Assert.Equal([640, 640, null, null], telegram.Calls.Select(static x => x.MessageThreadId));
    }

    [Fact]
    public async Task DeliverAnswer_StoresCustomPromptWithEveryPart()
    {
        using var telegram = new FakeTelegramApi();
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, ["часть 1", "часть 2"]);
        var customPrompt = AppliedCustomPrompt.ForUser(1001, "отвечай по-пиратски");

        await delivery.DeliverAnswerAsync(Command(), "ответ", customPrompt, new(), TestContext.Current.CancellationToken);

        Assert.All(storage.Stored, x => Assert.Same(customPrompt, x.CustomPrompt));
    }

    [Fact]
    public async Task SendLimitExceeded_StoresKnownDescriptionOfStopPicture()
    {
        using var telegram = new FakeTelegramApi();
        var storage = new FakeMessageStorage();
        var delivery = CreateDelivery(telegram, storage, []);

        await delivery.SendLimitExceededAsync(Command(), TestContext.Current.CancellationToken);

        var call = Assert.Single(telegram.Calls);
        Assert.Equal("sendPhoto", call.Method);
        var stored = Assert.Single(storage.History);
        Assert.True(stored.IsEphemeral);
        // Картинку отказа бот знает сам: описание записано сразу, и подчистке нечего отдавать vision-модели
        var photo = Assert.Single(stored.Media);
        Assert.Equal(DbMediaRecognitionStatus.Ready, photo.Status);
        Assert.Equal(EmbeddedResources.Stop.Description, photo.ShortDescription);
        var update = Assert.Single(storage.UpdatedMedia);
        Assert.Equal(photo.Id, update.Id);
    }

    private static LlmResponseDelivery CreateDelivery(FakeTelegramApi telegram, FakeMessageStorage storage, string[] parts)
    {
        return new(
            telegram.CreateClient(),
            new FixedPartsConverter(parts),
            storage,
            NullLogger<LlmResponseDelivery>.Instance,
            TimeSpan.Zero);
    }

    private static ChatWithLlmCommand Command(int? threadId = null, bool isTopic = false)
    {
        var message = new Message
        {
            Id = UserMessageId,
            Date = DateTime.UtcNow,
            Chat = new()
            {
                Id = TranscriptTestData.ChatId,
                Type = ChatType.Supergroup,
                Title = "Test"
            },
            From = new()
            {
                Id = 1001,
                FirstName = "Иван",
                Username = "ivan"
            },
            Text = "Альфа, расскажи",
            MessageThreadId = threadId,
            IsTopicMessage = isTopic
        };
        return new(message, UpdateType.Message, Self, message.Text);
    }

    private sealed class FixedPartsConverter(string[] parts) : ITelegramMarkdownConverter
    {
        public string[] ConvertToPartedTelegramMarkdown(string normalMarkdown, int partLengthLimit)
        {
            return parts;
        }

        public string ConvertToSolidTelegramMarkdown(string normalMarkdown)
        {
            return string.Join(Environment.NewLine, parts);
        }
    }
}

using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Tests.Telegram.Fakes;

namespace TgLlmBot.Tests.Telegram;

public sealed class CommandDispatcherTests : IDisposable
{
    private readonly BotHarness _bot = new();

    public void Dispose()
    {
        _bot.Dispose();
    }

    [Fact]
    public async Task ChatRoleShow_WithTrailingText_ShowsPromptAndDoesNotChangeIt()
    {
        _bot.Prompts.ChatPrompt = "будь вежлив";

        await _bot.DispatchAsync(TestMessages.Text("!chat_role_show please"));

        Assert.Empty(_bot.Prompts.Calls);
        Assert.Equal(["✅ Чат использует кастомный системный промпт", "будь вежлив"], _bot.SentTexts);
    }

    [Fact]
    public async Task ChatRole_IsCaseInsensitive_AndStoresOnlyThePromptText()
    {
        _bot.MakeCreator(TestMessages.UserId);

        await _bot.DispatchAsync(TestMessages.Text("!Chat_Role Ты Пират"));

        Assert.Equal([$"SetChatPrompt({BotHarness.GroupChatId}, [Ты Пират])"], _bot.Prompts.Calls);
    }

    [Fact]
    public async Task ChatRoleReset_AddressedToThisBot_Resets()
    {
        _bot.MakeCreator(TestMessages.UserId);
        _bot.Prompts.ChatPrompt = "будь вежлив";

        await _bot.DispatchAsync(TestMessages.Text("!chat_role_reset@TestBot"));

        Assert.Equal([$"ResetChatPrompt({BotHarness.GroupChatId})"], _bot.Prompts.Calls);
    }

    [Theory]
    [InlineData("!chat_roles")]
    [InlineData("!help@OtherBot")]
    [InlineData("!chat_role@OtherBot ты пират")]
    [InlineData("!unknown")]
    public async Task NotOurCommand_InGroup_IsOnlyStored(string text)
    {
        _bot.MakeCreator(TestMessages.UserId);

        await _bot.DispatchAsync(TestMessages.Text(text));

        Assert.Single(_bot.Storage.Stored);
        Assert.Empty(_bot.Prompts.Calls);
        Assert.Empty(_bot.Api.Calls);
        Assert.Empty(_bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task EmptyChatRole_AnswersWithHintAndKeepsPrompt()
    {
        _bot.MakeCreator(TestMessages.UserId);
        _bot.Prompts.ChatPrompt = "будь вежлив";

        await _bot.DispatchAsync(TestMessages.Text("!chat_role   "));

        Assert.Empty(_bot.Prompts.Calls);
        Assert.Equal("будь вежлив", _bot.Prompts.ChatPrompt);
        Assert.Contains("Напиши текст промпта", Assert.Single(_bot.SentTexts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyPersonalRole_AnswersWithHint()
    {
        await _bot.DispatchAsync(TestMessages.Text("!personal_role"));

        Assert.Empty(_bot.Prompts.Calls);
        Assert.Contains("Напиши текст промпта", Assert.Single(_bot.SentTexts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PersonalRole_KeepsMultilinePrompt()
    {
        await _bot.DispatchAsync(TestMessages.Text("!personal_role\nОтвечай кратко.\nБез эмодзи."));

        Assert.Equal([$"SetUserChatPrompt({BotHarness.GroupChatId}, {TestMessages.UserId}, [Отвечай кратко.\nБез эмодзи.])"], _bot.Prompts.Calls);
    }

    [Fact]
    public async Task ChatRole_FromRegularMember_IsDenied()
    {
        await _bot.DispatchAsync(TestMessages.Text("!chat_role ты пират"));

        Assert.Empty(_bot.Prompts.Calls);
        Assert.Single(_bot.Api.CallsOf("sendPhoto"));
    }

    [Theory]
    [InlineData("!help")]
    [InlineData("!ping")]
    [InlineData("!repo")]
    [InlineData("!model")]
    [InlineData("!chat_role_show")]
    [InlineData("!personal_role_show")]
    [InlineData("!sticker balzac")]
    [InlineData("!sticker hands")]
    public async Task EveryCommandReply_IsStoredInHistory(string text)
    {
        await _bot.DispatchAsync(TestMessages.Text(text));

        var botMessages = _bot.Storage.Stored.Where(static x => x.From?.Id == FakeBotApi.BotId).ToArray();
        Assert.NotEmpty(botMessages);
        Assert.Equal(_bot.Api.Calls.Count(static x => x.Method is "sendMessage" or "sendPhoto"), botMessages.Length);
    }

    [Fact]
    public async Task Sticker_UnknownName_ListsAvailable()
    {
        await _bot.DispatchAsync(TestMessages.Text("!sticker balzac"));

        Assert.Empty(_bot.Api.CallsOf("sendPhoto"));
        Assert.Equal(["Стикер отсутствует. Доступные стикеры: alz, hands"], _bot.SentTexts);
    }

    [Fact]
    public async Task SetLimitOff_RemovesPersonalLimit()
    {
        _bot.MakeCreator(TestMessages.AdminId);
        var command = TestMessages.Text("!set_limit off", fromId: TestMessages.AdminId).ReplyTo(TestMessages.User(42, "vasya"));

        await _bot.DispatchAsync(command);

        Assert.Equal([$"RemoveDailyLimit({BotHarness.GroupChatId}, 42)"], _bot.Limits.Calls);
        Assert.Equal(["✅ Персональный лимит для пользователя @vasya снят"], _bot.SentTexts);
    }

    [Fact]
    public async Task SetLimit_SetsPersonalLimit()
    {
        _bot.MakeCreator(TestMessages.AdminId);
        var command = TestMessages.Text("!set_limit 5", fromId: TestMessages.AdminId).ReplyTo(TestMessages.User(42, "vasya"));

        await _bot.DispatchAsync(command);

        Assert.Equal([$"SetDailyLimits({BotHarness.GroupChatId}, 42, 5)"], _bot.Limits.Calls);
    }

    [Fact]
    public async Task SetLimit_InForumTopicWithoutExplicitReply_AsksForReply()
    {
        _bot.MakeCreator(TestMessages.AdminId);
        var command = TestMessages.Text("!set_limit 5", fromId: TestMessages.AdminId).ReplyTo(TestMessages.User(42));
        command.IsTopicMessage = true;
        command.MessageThreadId = command.ReplyToMessage!.Id;
        command.ReplyToMessage.Text = null;
        command.ReplyToMessage.ForumTopicCreated = new() { Name = "Тема", IconColor = 0 };

        await _bot.DispatchAsync(command);

        Assert.Empty(_bot.Limits.Calls);
        Assert.Contains("реплаем", Assert.Single(_bot.SentTexts), StringComparison.Ordinal);
        Assert.Equal(command.MessageThreadId, _bot.Api.CallsOf("sendMessage")[0].Body["message_thread_id"]!.GetValue<int>());
    }

    [Fact]
    public async Task SetLimit_OnBotMessage_IsRefused()
    {
        _bot.MakeCreator(TestMessages.AdminId);
        var command = TestMessages.Text("!set_limit 5", fromId: TestMessages.AdminId).ReplyTo(_bot.Self);

        await _bot.DispatchAsync(command);

        Assert.Empty(_bot.Limits.Calls);
    }

    [Fact]
    public async Task SetLimit_Garbage_AnswersWithSyntax()
    {
        _bot.MakeCreator(TestMessages.AdminId);
        var command = TestMessages.Text("!set_limit много", fromId: TestMessages.AdminId).ReplyTo(TestMessages.User(42));

        await _bot.DispatchAsync(command);

        Assert.Empty(_bot.Limits.Calls);
        Assert.Contains("off", Assert.Single(_bot.SentTexts), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("!set_chat_limit off")]
    [InlineData("!set_chat_limit -1")]
    [InlineData("!Set_Chat_Limit OFF")]
    public async Task SetChatLimitOff_RemovesChatLimit(string text)
    {
        _bot.MakeCreator(TestMessages.AdminId);

        await _bot.DispatchAsync(TestMessages.Text(text, fromId: TestMessages.AdminId));

        Assert.Equal([$"RemoveChatDailyLimit({BotHarness.GroupChatId})"], _bot.Limits.Calls);
    }

    [Fact]
    public async Task SetChatLimit_FromRegularMember_IsDenied()
    {
        await _bot.DispatchAsync(TestMessages.Text("!set_chat_limit 0"));

        Assert.Empty(_bot.Limits.Calls);
        Assert.Single(_bot.Api.CallsOf("sendPhoto"));
    }

    [Fact]
    public async Task DocumentCaptionAddressingBot_GoesToLlm()
    {
        var message = TestMessages.Text(null);
        message.Caption = "Альфа, что в файле?";
        message.Document = new() { FileId = "doc", FileUniqueId = "doc-u", FileName = "report.pdf", MimeType = "application/pdf" };

        await _bot.DispatchAsync(message);

        Assert.Single(_bot.Storage.Stored);
        var request = Assert.Single(_bot.LlmQueues.Enqueued);
        Assert.Equal("Альфа, что в файле?", request.Prompt);
        // Документ модели не показать - распознавать нечего
        Assert.Empty(_bot.MediaQueues.Enqueued);
    }

    [Fact]
    public async Task VoiceWithoutAddressing_IsStoredButNotAnswered()
    {
        var message = TestMessages.Text(null);
        message.Voice = new() { FileId = "voice", FileUniqueId = "voice-u", Duration = 3 };

        await _bot.DispatchAsync(message);

        Assert.Single(_bot.Storage.Stored);
        Assert.Empty(_bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task ServiceMessage_IsNotStored()
    {
        var message = TestMessages.Text(null);
        message.NewChatMembers = [TestMessages.User(42)];

        await _bot.DispatchAsync(message);

        Assert.Empty(_bot.Storage.Stored);
    }

    [Theory]
    [InlineData("Альфа, привет", true)]
    [InlineData("Альфа-банк опять упал", false)]
    [InlineData("альфач", false)]
    public async Task AddressingByName_NeedsWordBoundary(string text, bool expectedLlmRequest)
    {
        await _bot.DispatchAsync(TestMessages.Text(text));

        Assert.Equal(expectedLlmRequest ? 1 : 0, _bot.LlmQueues.Enqueued.Count);
    }

    [Fact]
    public async Task MentionOfBot_GoesToLlm()
    {
        var message = TestMessages.Text("глянь @TestBot, что тут");
        message.Entities = [new() { Type = MessageEntityType.Mention, Offset = 6, Length = 8 }];

        await _bot.DispatchAsync(message);

        Assert.Single(_bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task HistoryOnly_StoresWithoutCommandOrLlm()
    {
        await _bot.DispatchAsync(TestMessages.Text("!ping"), MessageDispatchMode.HistoryOnly);
        await _bot.DispatchAsync(TestMessages.Text("Альфа, привет"), MessageDispatchMode.HistoryOnly);

        Assert.Equal(2, _bot.Storage.Stored.Count);
        Assert.Empty(_bot.Api.Calls);
        Assert.Empty(_bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task PhotoWaitingForDescription_IsQueuedForRecognition()
    {
        var message = TestMessages.Text(null);
        message.Photo = [new() { FileId = "photo", FileUniqueId = "photo-u", Width = 10, Height = 10 }];

        await _bot.DispatchAsync(message, MessageDispatchMode.HistoryOnly);

        Assert.Single(_bot.MediaQueues.Enqueued);
    }

    [Fact]
    public async Task EditWithAlreadyDescribedPhoto_IsNotQueuedAgain()
    {
        _bot.Storage.MediaStatus = static _ => DbMediaRecognitionStatus.Ready;
        var message = TestMessages.Text(null);
        message.Caption = "поправил подпись";
        message.Photo = [new() { FileId = "photo", FileUniqueId = "photo-u", Width = 10, Height = 10 }];

        await _bot.DispatchAsync(message, MessageDispatchMode.HistoryOnly);

        Assert.Single(_bot.Storage.Stored);
        Assert.Empty(_bot.MediaQueues.Enqueued);
    }

    [Fact]
    public async Task PrivateChat_AnyTextGoesToLlm()
    {
        await _bot.DispatchAsync(TestMessages.Text("как дела?", BotHarness.PrivateChatId, BotHarness.PrivateChatId));

        Assert.Single(_bot.LlmQueues.Enqueued);
    }

    [Fact]
    public async Task Command_IsNotSentToLlm()
    {
        await _bot.DispatchAsync(TestMessages.Text("!ping", BotHarness.PrivateChatId, BotHarness.PrivateChatId));

        Assert.Empty(_bot.LlmQueues.Enqueued);
        Assert.Equal(["Pong"], _bot.SentTexts);
    }

    [Fact]
    public async Task Help_DescribesLimitRemoval()
    {
        await _bot.DispatchAsync(TestMessages.Text("!help"));

        var help = Assert.Single(_bot.SentTexts);
        Assert.Contains("`!set_limit off`", help, StringComparison.Ordinal);
        Assert.Contains("`!set_chat_limit off`", help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_WhenLlmIsNotPaid_IsNeitherACommandNorInHelp()
    {
        await _bot.DispatchAsync(TestMessages.Text("!usage"));
        Assert.Empty(_bot.Api.Calls);

        await _bot.DispatchAsync(TestMessages.Text("!help"));
        Assert.DoesNotContain("!usage", Assert.Single(_bot.SentTexts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_WhenLlmIsPaid_RepliesWithStatsAndStoresReply()
    {
        using var bot = new BotHarness(isLlmPaid: true);
        bot.KeyUsage.Stats = new(2.5m, null, null);

        await bot.DispatchAsync(TestMessages.Text("!usage"));
        await bot.DispatchAsync(TestMessages.Text("!help"));

        Assert.Equal(
            "Лимит (текущий): не задан\nОсталось (от текущего лимита): без ограничений\nИспользовано (за всё время): 2.500 USD",
            bot.SentTexts[0],
            ignoreLineEndingDifferences: true);
        Assert.Contains("`!usage`", bot.SentTexts[1], StringComparison.Ordinal);
        Assert.Equal(2, bot.Storage.Stored.Count(static x => x.From?.Id == FakeBotApi.BotId));
    }

    [Fact]
    public async Task Usage_Failure_RepliesWithExceptionText()
    {
        using var bot = new BotHarness(isLlmPaid: true);
        bot.KeyUsage.FailWith = new TimeoutException("The key info request timed out after 15 s.");

        await bot.DispatchAsync(TestMessages.Text("!usage"));

        Assert.Equal(["The key info request timed out after 15 s."], bot.SentTexts);
    }

    [Fact]
    public async Task LongErrorText_IsCutToTelegramLimit()
    {
        using var bot = new BotHarness(isLlmPaid: true);
        bot.KeyUsage.FailWith = new InvalidOperationException(new string('x', 5000));

        await bot.DispatchAsync(TestMessages.Text("!usage"));

        var text = Assert.Single(bot.SentTexts);
        Assert.Equal(4096, text.Length);
        Assert.EndsWith("…", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Album_IsAnsweredOnce()
    {
        static Message Part(string? caption)
        {
            var message = TestMessages.Text(null);
            message.Caption = caption;
            message.MediaGroupId = "album-1";
            message.Photo = [new() { FileId = "p", FileUniqueId = Guid.NewGuid().ToString(), Width = 10, Height = 10 }];
            return message;
        }

        await _bot.DispatchAsync(Part("Альфа, что на фото?"));
        await _bot.DispatchAsync(Part("Альфа, что на фото?"));

        Assert.Single(_bot.LlmQueues.Enqueued);
        Assert.Equal(2, _bot.MediaGroups.Registered.Count);
    }
}

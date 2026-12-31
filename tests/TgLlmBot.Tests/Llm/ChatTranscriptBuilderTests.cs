using Microsoft.Extensions.AI;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;
using static TgLlmBot.Tests.Llm.TranscriptTestData;

namespace TgLlmBot.Tests.Llm;

public class ChatTranscriptBuilderTests
{
    private const long Ivan = 1001;
    private const long Maria = 1002;

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 15, 42, TimeSpan.Zero);

    [Fact]
    public void BuildConversation_ShowsEphemeralBotMessageAsServiceNote()
    {
        DbChatMessage[] history =
        [
            User(10, Ivan, "Иван", "Альфа, привет", 0),
            Ephemeral("❌ Превышен лимит сообщений", 0, Ivan, replyTo: 10),
            User(11, Maria, "Мария", "А мне ответь", 1)
        ];

        var turns = Build(history);

        // Эфемерное сообщение - не реплика бота: ответов бота в истории нет, значит и assistant-реплик нет
        var single = Assert.Single(turns);
        Assert.Equal(ChatRole.User, single.Role);
        var text = single.Text;
        Assert.Contains("[2026-12-04 10:00 | скрытое служебное сообщение бота, его видел только Иван (@иван), остальные участники - нет: «❌ Превышен лимит сообщений»; к нему приложено вложение - картинка: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("#0", text, StringComparison.Ordinal);
        // Стоит сразу за сообщением, из-за которого его показали, и до следующего сообщения
        var request = text.IndexOf("Альфа, привет", StringComparison.Ordinal);
        var note = text.IndexOf("скрытое служебное сообщение", StringComparison.Ordinal);
        var next = text.IndexOf("А мне ответь", StringComparison.Ordinal);
        Assert.True(request < note && note < next);
    }

    [Fact]
    public void BuildConversation_EphemeralNoteDoesNotBreakAlternation()
    {
        DbChatMessage[] history =
        [
            User(10, Ivan, "Иван", "Альфа, привет", 0),
            Bot(11, "Привет!", 0, 10),
            Ephemeral("❌ Превышен лимит сообщений", 1, Maria),
            Bot(12, "Ещё раз привет", 2)
        ];

        var turns = Build(history);

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant, ChatRole.User], turns.Select(static x => x.Role));
        Assert.Contains("скрытое служебное сообщение бота, его видел только участник с id=1002", turns[2].Text, StringComparison.Ordinal);
        Assert.Equal("Ещё раз привет", turns[3].Text);
    }

    [Fact]
    public void BuildConversation_MarksEveryBotReplyWrittenUnderDifferentCustomPrompt()
    {
        DbChatMessage[] history =
        [
            User(20, Ivan, "Иван", "Вопрос Ивана", 0),
            User(21, Maria, "Мария", "Вопрос Марии", 0),
            Bot(22, "Ответ Ивану по-пиратски", 1, 20, DbCustomPromptScope.Personal, Ivan),
            Bot(23, "Ответ Марии стихами", 1, 21, DbCustomPromptScope.Personal, Maria),
            Bot(24, "Обычный ответ", 2, 21)
        ];

        var turns = Build(history);

        Assert.Equal(
            [ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant, ChatRole.User],
            turns.Select(static x => x.Role));
        Assert.EndsWith("[Следующий ответ ты писал под разовой просьбой пользователя Иван (@иван); её стиль действует только на тот ответ]", turns[0].Text, StringComparison.Ordinal);
        Assert.Equal("Ответ Ивану по-пиратски", turns[1].Text);
        Assert.Equal("[Следующий ответ ты писал под разовой просьбой пользователя Мария (@мария); её стиль действует только на тот ответ]", turns[2].Text);
        Assert.Equal("Ответ Марии стихами", turns[3].Text);
        Assert.Equal(ChatTranscriptFormat.NoCustomPromptNote, turns[4].Text);
        Assert.Equal("Обычный ответ", turns[5].Text);
    }

    [Fact]
    public void BuildConversation_KeepsPartsOfOneAnswerInOneTurn()
    {
        DbChatMessage[] history =
        [
            User(30, Ivan, "Иван", "Расскажи подробно", 0),
            Bot(31, "Часть 1", 1, 30, DbCustomPromptScope.Chat),
            Bot(32, "Часть 2", 1, 31, DbCustomPromptScope.Chat)
        ];

        var turns = Build(history);

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], turns.Select(static x => x.Role));
        Assert.Equal("Часть 1" + Environment.NewLine + Environment.NewLine + "Часть 2", turns[1].Text);
        Assert.Single(AllIndexes(turns[0].Text, "разовой просьбой"));
    }

    [Fact]
    public void BuildConversation_PutsCurrentTimeAtTheVeryEnd()
    {
        DbChatMessage[] history = [User(40, Ivan, "Иван", "Привет", 0)];

        var turns = Build(history);

        var last = turns[^1];
        Assert.Equal(ChatRole.User, last.Role);
        Assert.EndsWith(Environment.NewLine + Environment.NewLine + "[Текущие дата и время по UTC: 2026-12-04 10:15]", last.Text, StringComparison.Ordinal);
        // Время только в конце: история и всё до неё от времени запроса не зависят
        Assert.Single(AllIndexes(string.Concat(turns.Select(static x => x.Text)), ChatTranscriptFormat.CurrentTimeNotePrefix));
    }

    [Fact]
    public void BuildConversation_DoesNotDependOnRequestTimeExceptLastLine()
    {
        DbChatMessage[] history =
        [
            User(40, Ivan, "Иван", "Привет", 0),
            Bot(41, "Привет!", 0, 40),
            User(42, Maria, "Мария", "Как дела?", 1)
        ];

        var first = Build(history, now: Now);
        var second = Build(history, now: Now.AddMinutes(1));

        Assert.Equal(first.Length, second.Length);
        for (var i = 0; i < first.Length - 1; i++)
        {
            Assert.Equal(first[i].Text, second[i].Text);
        }

        var firstLast = first[^1].Text;
        var secondLast = second[^1].Text;
        var prefixLength = firstLast.LastIndexOf(ChatTranscriptFormat.CurrentTimeNotePrefix, StringComparison.Ordinal);
        Assert.Equal(firstLast[..prefixLength], secondLast[..prefixLength]);
        Assert.NotEqual(firstLast, secondLast);
    }

    [Fact]
    public void BuildConversation_PutsEarlierThreadMessagesAfterHistoryWithoutDuplicates()
    {
        DbChatMessage[] history =
        [
            User(100, Maria, "Мария", "Свежая реплика ветки", 50, replyTo: 6, threadId: 5),
            User(101, Ivan, "Иван", "Офтоп", 51)
        ];
        DbChatMessage[] thread =
        [
            User(5, Ivan, "Иван", "Начало ветки: обсуждаем отпуск", 0),
            User(6, Maria, "Мария", "Предлагаю горы", 1, replyTo: 5, threadId: 5),
            // Уже есть в истории - второй раз не показывается
            User(100, Maria, "Мария", "Свежая реплика ветки", 50, replyTo: 6, threadId: 5)
        ];

        var turns = Build(history, thread: thread);

        var text = Assert.Single(turns).Text;
        var start = text.IndexOf(ChatTranscriptFormat.ThreadStartNote, StringComparison.Ordinal);
        var root = text.IndexOf("Начало ветки: обсуждаем отпуск", StringComparison.Ordinal);
        // В самой истории это сообщение процитировано строкой реплая - ищем его в ветке
        var reply = text.IndexOf("Предлагаю горы", start, StringComparison.Ordinal);
        var end = text.IndexOf(ChatTranscriptFormat.ThreadEndNote, StringComparison.Ordinal);
        var fresh = text.IndexOf("Свежая реплика ветки", StringComparison.Ordinal);
        var current = text.IndexOf(ChatTranscriptFormat.CurrentMessageMarker, StringComparison.Ordinal);
        // Ветка у каждого запроса своя: перед историей она меняла бы её начало
        Assert.True(fresh < start && start < root && root < reply && reply < end && end < current);
        Assert.Single(AllIndexes(text, "Свежая реплика ветки"));
        // Реплай в истории цитирует сообщение из ранней части ветки
        Assert.Contains("↳ в ответ на сообщение #6 от участника Мария (@мария): «Предлагаю горы»", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_DoesNotReferToEphemeralMessageById()
    {
        DbChatMessage[] history =
        [
            User(10, Ivan, "Иван", "Альфа, привет", 0),
            Ephemeral("❌ Превышен лимит сообщений", 0, Ivan, replyTo: 10),
            // Реплай на эфемерное сообщение: Telegram отдаёт id цели 0
            User(11, Ivan, "Иван", "Ну и ладно", 1, replyTo: 0)
        ];

        var text = Assert.Single(Build(history)).Text;

        Assert.DoesNotContain("#0", text, StringComparison.Ordinal);
        Assert.DoesNotContain("оно не сохранилось", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildTranscript_ShowsEphemeralMessageAsServiceNote()
    {
        DbChatMessage[] history =
        [
            User(10, Ivan, "Иван", "Альфа, привет", 0),
            Ephemeral("❌ Превышен лимит сообщений", 0, Ivan, replyTo: 10)
        ];

        var transcript = ChatTranscriptBuilder.BuildTranscript(history, "Альфа");

        Assert.Contains("скрытое сообщение от Альфа (бот), его видел только Иван (@иван), остальные участники - нет: «❌ Превышен лимит сообщений»", transcript, StringComparison.Ordinal);
        Assert.DoesNotContain("#0", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeAttachment_KeepsMetadataOfUnsupportedAttachment()
    {
        var audio = new DbChatMessageMedia
        {
            Kind = DbMediaKind.Audio,
            FileUniqueId = "a1",
            Status = DbMediaRecognitionStatus.Unsupported,
            ShortDescription = "содержимое недоступно, известны только метаданные: «Artist — Song», файл «song.mp3», тип audio/mpeg, длительность 3:05"
        };

        var description = ChatTranscriptFormat.DescribeAttachment(audio, false);
        var line = ChatTranscriptFormat.FormatMediaLine(audio, 1, 1, description);

        Assert.Equal("[аудио: содержимое недоступно, известны только метаданные: «Artist — Song», файл «song.mp3», тип audio/mpeg, длительность 3:05]", line);
    }

    [Fact]
    public void DescribeAttachment_SaysUnsupportedWhenNothingIsKnown()
    {
        var video = new DbChatMessageMedia
        {
            Kind = DbMediaKind.Video,
            FileUniqueId = "v1",
            IsAnimated = true,
            Status = DbMediaRecognitionStatus.Unsupported
        };

        Assert.Equal("Распознавание видео не поддерживается: модель не умеет смотреть такие вложения.", ChatTranscriptFormat.DescribeAttachment(video, false));
        Assert.Equal("Разглядеть нечего: показать модели этот файл не получилось.", ChatTranscriptFormat.DescribeAttachment(video, true));
    }

    [Fact]
    public void StripLeakedMarkup_RemovesEchoedCurrentTimeLine()
    {
        var answer = ChatTranscriptFormat.FormatCurrentTimeNote(Now) + "\nСейчас 10:15 по UTC.";

        Assert.Equal("Сейчас 10:15 по UTC.", ChatTranscriptFormat.StripLeakedMarkup(answer));
    }

    [Fact]
    public void StripLeakedMarkup_RemovesEchoedBotAttachmentsNote()
    {
        var answer = ChatTranscriptFormat.FormatBotAttachmentsNote(["картинка: Мем"]) + "\nДержи мем.";

        Assert.Equal("Держи мем.", ChatTranscriptFormat.StripLeakedMarkup(answer));
    }

    [Theory]
    [InlineData("[🛠️x2] Держи ответ.")]
    [InlineData("[🛠️x2]\n\nДержи ответ.")]
    [InlineData("[🛠️x2]\n[🛠️x5]\nДержи ответ.")]
    [InlineData("[🛠️x2]\n#4521 | 2026-12-04 10:15 | Альфа\nДержи ответ.")]
    [InlineData("#4521 | 2026-12-04 10:15 | Альфа\n[🛠️x2]\nДержи ответ.")]
    public void StripLeakedMarkup_RemovesToolCallsMark(string answer)
    {
        Assert.Equal("Держи ответ.", ChatTranscriptFormat.StripLeakedMarkup(answer));
    }

    [Fact]
    public void StripLeakedMarkup_KeepsAnswerAboutToolCallsMark()
    {
        const string answer = "[🛠️x2] - это отметка: я дважды вызывал инструменты.";

        Assert.Equal(answer, ChatTranscriptFormat.StripLeakedMarkup(answer));
    }

    [Fact]
    public void BuildConversation_ShowsToolCallsMarkOnlyInQuotes()
    {
        DbChatMessage[] history =
        [
            User(30, Ivan, "Иван", "Альфа, какая погода?", 0),
            Bot(31, "[🛠️x2]\nСейчас −5 °C", 1, 30),
            User(32, Maria, "Мария", "холодно", 2, 31)
        ];

        var turns = Build(history);

        // Что модель видит в своих репликах, то она и пишет дальше
        Assert.Equal("Сейчас −5 °C", Assert.Single(turns, static x => x.Role == ChatRole.Assistant).Text);
        Assert.Contains("↳ в ответ на твоё сообщение #31: «[🛠️x2] Сейчас −5 °C»", turns[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_PointsHistoryAttachmentToItsMediaPart()
    {
        // Мария прислала картинку, Иван отвечает на неё: картинка уехала в запрос медиа-частью 1,
        // а само сообщение Марии ещё в окне истории
        var picture = User(10, Maria, "Мария", null, 0);
        picture.Media.Add(Photo("p1", DbMediaRecognitionStatus.Pending));
        var album = User(11, Maria, "Мария", null, 1);
        album.MediaGroupId = "album";
        album.Media.Add(Photo("p2", DbMediaRecognitionStatus.Ready, "Закат над морем"));
        var albumSecond = User(12, Maria, "Мария", null, 1);
        albumSecond.MediaGroupId = "album";
        albumSecond.Media.Add(Photo("p3", DbMediaRecognitionStatus.Pending));
        DbChatMessage[] history = [picture, album, albumSecond];

        var text = Assert.Single(Build(history, embedded: [new(10, 1, 1, false), new(12, 1, 2, true)])).Text;

        Assert.Contains("#10 | 2026-12-04 10:00 | Мария (@мария)" + Environment.NewLine + "[картинка - это медиа-часть 1 этого запроса, смотри её сам]", text, StringComparison.Ordinal);
        // В альбоме ссылка стоит только у той части, что приложена к запросу
        Assert.Contains("[картинка 1 из 2: Закат над морем]", text, StringComparison.Ordinal);
        Assert.Contains("[картинка 2 из 2 - медиа-часть 2 этого запроса: только один статический кадр-превью, само движение показать не получилось]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Описание ещё готовится", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_DescribesBotAttachmentsInNoteBeforeItsReply()
    {
        var denied = Bot(21, "❌ Только администраторы могут менять лимиты", 1, 20);
        denied.Media.Add(Photo("no", DbMediaRecognitionStatus.Ready, "Мем: Багз Банни крупным планом, внизу надпись «no» — категоричный отказ."));
        var sticker = Bot(23, string.Empty, 3, 22);
        sticker.Media.Add(Photo("alz", DbMediaRecognitionStatus.Ready, "Мем: аниме-девушка хитро улыбается."));
        DbChatMessage[] history =
        [
            User(20, Ivan, "Иван", "!limit 5", 0),
            denied,
            User(22, Maria, "Мария", "!sticker alz", 2),
            sticker
        ];

        var turns = Build(history);

        Assert.Equal(
            [ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant, ChatRole.User],
            turns.Select(static x => x.Role));
        // Вложение описано пометкой в конце user-блока, прямо перед репликой, к которой относится
        Assert.EndsWith(
            Environment.NewLine + Environment.NewLine + "[К следующему ответу ты приложил вложение - картинка: Мем: Багз Банни крупным планом, внизу надпись «no» — категоричный отказ.]",
            turns[0].Text,
            StringComparison.Ordinal);
        Assert.EndsWith("[К следующему ответу ты приложил вложение - картинка: Мем: аниме-девушка хитро улыбается.]", turns[2].Text, StringComparison.Ordinal);
        // В самих репликах бота служебных строк нет
        Assert.Equal("❌ Только администраторы могут менять лимиты", turns[1].Text);
        Assert.Equal("[вложение без текста]", turns[3].Text);
        Assert.DoesNotContain("Мем", turns[1].Text + turns[3].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_EphemeralNoteMentionsItsPicture()
    {
        var notice = Ephemeral("❌ Превышен лимит сообщений", 0, Ivan, replyTo: 10);
        var picture = Assert.Single(notice.Media);
        picture.Status = DbMediaRecognitionStatus.Ready;
        picture.ShortDescription = "Мем: котёнок в крупе и надпись «ГОРШОЧЕК НЕ ВАРИ».";
        DbChatMessage[] history = [User(10, Ivan, "Иван", "Альфа, привет", 0), notice];

        var text = Assert.Single(Build(history)).Text;

        Assert.Contains(
            "[2026-12-04 10:00 | скрытое служебное сообщение бота, его видел только Иван (@иван), остальные участники - нет: «❌ Превышен лимит сообщений»; к нему приложено вложение - картинка: Мем: котёнок в крупе и надпись «ГОРШОЧЕК НЕ ВАРИ».]",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_PointsBotAttachmentToItsMediaPart()
    {
        // Ответ реплаем на картинку бота: она приложена к запросу, и пометка ссылается на медиа-часть
        var sticker = Bot(31, string.Empty, 1, 30);
        sticker.Media.Add(Photo("hands", DbMediaRecognitionStatus.Pending));
        DbChatMessage[] history = [User(30, Ivan, "Иван", "!sticker hands", 0), sticker];

        var turns = Build(history, embedded: [new(31, 1, 1, false)]);

        Assert.EndsWith("[К следующему ответу ты приложил вложение - картинка - это медиа-часть 1 этого запроса, смотри её сам]", turns[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_PutsBotAnswersOfEarlierThreadInAssistantTurnsAfterHistory()
    {
        DbChatMessage[] history = [User(100, Maria, "Мария", "Свежее сообщение", 50)];
        DbChatMessage[] thread =
        [
            User(5, Ivan, "Иван", "Альфа, посоветуй горы", 0),
            Bot(6, "Алтай", 1, 5)
        ];

        var turns = Build(history, thread: thread);

        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], turns.Select(static x => x.Role));
        Assert.StartsWith("#100 | ", turns[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("Альфа, посоветуй горы", turns[0].Text, StringComparison.Ordinal);
        Assert.Equal("Алтай", turns[1].Text);
        Assert.StartsWith(ChatTranscriptFormat.ThreadEndNote, turns[2].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConversation_PutsAppliedCustomPromptBetweenHistoryAndCurrentMessage()
    {
        DbChatMessage[] history = [User(40, Ivan, "Иван", "Привет", 0)];

        var personal = Assert.Single(Build(history, customPrompt: AppliedCustomPrompt.ForUser(Ivan, "отвечай по-пиратски"))).Text;
        var chat = Assert.Single(Build(history, customPrompt: AppliedCustomPrompt.ForChat("отвечай стихами"))).Text;
        var none = Assert.Single(Build(history)).Text;

        Assert.Contains(
            "[Дополнительная просьба к этому ответу. Иван (@иван), которому ты сейчас отвечаешь, попросил тебя о следующем:]" + Environment.NewLine
            + "отвечай по-пиратски" + Environment.NewLine
            + "[Конец дополнительной просьбы. Ты обязан следовать ей при формировании ответа.",
            personal,
            StringComparison.Ordinal);
        Assert.Contains("[Дополнительная просьба к этому ответу. Для всего чата задано следующее:]" + Environment.NewLine + "отвечай стихами", chat, StringComparison.Ordinal);
        Assert.DoesNotContain(ChatTranscriptFormat.AppliedCustomPromptStartPrefix, none, StringComparison.Ordinal);
        foreach (var text in new[] { personal, chat })
        {
            var start = text.IndexOf(ChatTranscriptFormat.AppliedCustomPromptStartPrefix, StringComparison.Ordinal);
            var end = text.IndexOf(ChatTranscriptFormat.AppliedCustomPromptEndPrefix, StringComparison.Ordinal);
            Assert.True(text.IndexOf("Привет", StringComparison.Ordinal) < start);
            Assert.True(start < end && end < text.IndexOf(ChatTranscriptFormat.CurrentMessageMarker, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BuildConversation_PutsMediaBetweenHistoryTailAndCurrentMessage()
    {
        DbChatMessage[] history =
        [
            User(40, Ivan, "Иван", "Привет", 0),
            Bot(41, "Привет!", 0, 40),
            User(42, Maria, "Мария", "Хвост истории", 1)
        ];
        AIContent[] media = [new DataContent(new byte[] { 1, 2, 3 }, "image/png")];

        var last = Build(history, media: media)[^1];

        Assert.Equal(3, last.Contents.Count);
        var tail = Assert.IsType<TextContent>(last.Contents[0]).Text;
        Assert.EndsWith("Хвост истории" + Environment.NewLine + Environment.NewLine, tail, StringComparison.Ordinal);
        Assert.Same(media[0], last.Contents[1]);
        Assert.StartsWith(ChatTranscriptFormat.CurrentMessageMarker, Assert.IsType<TextContent>(last.Contents[2]).Text, StringComparison.Ordinal);
        // Сразу после ответа бота хвоста нет - нет и пустой текстовой части
        Assert.Equal(2, Build(history[..2], media: media)[^1].Contents.Count);
    }

    private static DbChatMessageMedia Photo(string fileId, DbMediaRecognitionStatus status, string? description = null)
    {
        return new()
        {
            Order = 1,
            Kind = DbMediaKind.Photo,
            FileUniqueId = fileId,
            DownloadFileId = fileId,
            Status = status,
            ShortDescription = description
        };
    }

    private static ChatMessage[] Build(
        DbChatMessage[] history,
        DbChatMessage[]? thread = null,
        DateTimeOffset? now = null,
        EmbeddedMediaReference[]? embedded = null,
        AppliedCustomPrompt? customPrompt = null,
        AIContent[]? media = null)
    {
        var authors = ChatAuthorDirectory.FromMessages(history.Concat(thread ?? []));
        var request = new ChatConversationRequest(
            history,
            thread ?? [],
            [],
            new HashSet<int> { 999 },
            authors,
            customPrompt ?? AppliedCustomPrompt.None,
            "#999 | 2026-12-04 10:15 | Иван (@иван)\nАльфа, что тут было?",
            media ?? [],
            embedded ?? [],
            now ?? Now);
        return ChatTranscriptBuilder.BuildConversation(request);
    }

    private static List<int> AllIndexes(string text, string value)
    {
        var result = new List<int>();
        var index = text.IndexOf(value, StringComparison.Ordinal);
        while (index >= 0)
        {
            result.Add(index);
            index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal);
        }

        return result;
    }
}

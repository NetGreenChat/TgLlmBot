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
        Assert.Contains("[2026-12-04 10:00 | скрытое служебное сообщение бота, его видел только Иван (@иван), остальные участники - нет: «❌ Превышен лимит сообщений»]", text, StringComparison.Ordinal);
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
    public void BuildConversation_PrependsEarlierThreadMessagesWithoutDuplicates()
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
        var reply = text.IndexOf("Предлагаю горы", StringComparison.Ordinal);
        var gap = text.IndexOf(ChatTranscriptFormat.ThreadGapNote, StringComparison.Ordinal);
        var fresh = text.IndexOf("Свежая реплика ветки", StringComparison.Ordinal);
        Assert.True(start == 0 && start < root && root < reply && reply < gap && gap < fresh);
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

    private static ChatMessage[] Build(DbChatMessage[] history, DbChatMessage[]? thread = null, DateTimeOffset? now = null)
    {
        var authors = ChatAuthorDirectory.FromMessages(history.Concat(thread ?? []));
        var request = new ChatConversationRequest(
            history,
            thread ?? [],
            [],
            new HashSet<int> { 999 },
            authors,
            "#999 | 2026-12-04 10:15 | Иван (@иван)\nАльфа, что тут было?",
            [],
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

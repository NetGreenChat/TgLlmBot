using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Commands.ChatWithLlm;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.Configuration.Options.Llm;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Media;
using TgLlmBot.Services.Resources;
using TgLlmBot.Services.Telegram.Markdown;
using TgLlmBot.Tests.Llm.Fakes;

namespace TgLlmBot.Tests.Llm;

public class DefaultLlmChatHandlerTests
{
    private const long ChatId = TranscriptTestData.ChatId;
    private const long MegaByte = 1024 * 1024;

    private static readonly DateTime Now = new(2026, 12, 4, 10, 15, 0, DateTimeKind.Utc);

    private static readonly User Self = new()
    {
        Id = FakeTelegramApi.BotId,
        IsBot = true,
        FirstName = "Альфа",
        Username = "alpha_test_bot"
    };

    private static readonly User Ivan = new()
    {
        Id = 1001,
        FirstName = "Иван",
        Username = "ivan"
    };

    private static readonly User Maria = new()
    {
        Id = 1002,
        FirstName = "Мария",
        Username = "masha"
    };

    [Fact]
    public async Task RejectedVideo_IsDroppedAndRequestRetriedWithPicture()
    {
        using var setup = new Setup((index, _) => index == 0
            ? FakeLlmServer.ErrorResponse(HttpStatusCode.BadRequest, "video decode error: invalid data found when processing input")
            : FakeLlmServer.TextResponse("На картинке кот, видео не открылось"));
        var replied = setup.AddMessage(9, Maria, null, -2, media: Media(DbMediaKind.Photo, "p1"));
        replied.Caption = "Смотри, кот";
        var current = setup.AddMessage(10, Ivan, null, 0, replyTo: 9, media: Media(DbMediaKind.Video, "v1"));
        current.Caption = "Альфа, сравни";
        setup.Preparer.Prepared["p1"] = PreparedMedia.Image([1, 2, 3], "image/png");
        setup.Preparer.Prepared["v1"] = PreparedMedia.VideoFile([4, 5, 6], "video/webm");

        await setup.RunAsync(current, Ivan, replyTo: replied);

        Assert.Equal(2, setup.Llm.Requests.Count);
        Assert.Contains("video_url", setup.Llm.Requests[0], StringComparison.Ordinal);
        Assert.Contains("image_url", setup.Llm.Requests[0], StringComparison.Ordinal);
        var retry = setup.Llm.Requests[1];
        Assert.DoesNotContain("video_url", retry, StringComparison.Ordinal);
        Assert.Contains("image_url", retry, StringComparison.Ordinal);
        var text = LastUserText(retry);
        Assert.Contains("[видео: Разглядеть не удалось: сервер модели не смог открыть это вложение.]", text, StringComparison.Ordinal);
        Assert.Contains("[картинка - это медиа-часть 1 этого запроса, смотри её сам]", text, StringComparison.Ordinal);
        Assert.Equal("На картинке кот, видео не открылось", Assert.Single(setup.Telegram.Sent).Text);
        Assert.Equal(0, setup.Limits.Refunded);
    }

    [Fact]
    public async Task ReplyToPictureStillInHistory_HistoryPointsToItsMediaPart()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("На картинке кот"));
        var replied = setup.AddMessage(9, Maria, null, -2, media: Media(DbMediaKind.Photo, "p1"));
        replied.Caption = "Смотри, кот";
        var current = setup.AddMessage(10, Ivan, "Альфа, что на картинке?", 0, replyTo: 9);
        setup.Preparer.Prepared["p1"] = PreparedMedia.Image([1, 2, 3], "image/png");

        await setup.RunAsync(current, Ivan, replyTo: replied);

        // Картинка ещё не описана, но уже приложена к запросу: и в истории, и в строке реплая на
        // неё ссылается медиа-часть, а не статус «описание ещё готовится»
        var text = LastUserText(Assert.Single(setup.Llm.Requests));
        Assert.Contains("image_url", setup.Llm.Requests[0], StringComparison.Ordinal);
        Assert.Contains("#9 | 2026-12-04 10:13 | Мария (@masha)" + Environment.NewLine + "[картинка - это медиа-часть 1 этого запроса, смотри её сам]", text, StringComparison.Ordinal);
        Assert.Equal(2, AllIndexes(text, "[картинка - это медиа-часть 1 этого запроса, смотри её сам]").Count);
        Assert.DoesNotContain("Описание ещё готовится", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RejectedOnlyAttachment_IsDescribedWithText()
    {
        using var setup = new Setup((index, _) => index == 0
            ? FakeLlmServer.ErrorResponse(HttpStatusCode.BadRequest, "video decode error")
            : FakeLlmServer.TextResponse("Видео не открылось"));
        var media = Media(DbMediaKind.Video, "v1");
        media.ShortDescription = "Кот прыгает на стол";
        var current = setup.AddMessage(10, Ivan, null, 0, media: media);
        current.Caption = "Альфа, что тут?";
        setup.Preparer.Prepared["v1"] = PreparedMedia.VideoFile([4, 5, 6], "video/webm");

        await setup.RunAsync(current, Ivan);

        Assert.Equal(2, setup.Llm.Requests.Count);
        Assert.DoesNotContain("video_url", setup.Llm.Requests[1], StringComparison.Ordinal);
        Assert.Contains("[видео: Кот прыгает на стол]", LastUserText(setup.Llm.Requests[1]), StringComparison.Ordinal);
        Assert.Single(setup.Telegram.Sent);
    }

    [Fact]
    public async Task RequestTooLarge_DropsVideoWithoutCallingItBroken()
    {
        using var setup = new Setup((index, _) => index == 0
            ? FakeLlmServer.ErrorResponse(HttpStatusCode.BadRequest, "Failed to buffer the request body: length limit exceeded")
            : FakeLlmServer.TextResponse("Видео пока не разглядел"));
        var current = setup.AddMessage(10, Ivan, null, 0, media: Media(DbMediaKind.Video, "v1"));
        current.Caption = "Альфа, что на видео?";
        setup.Preparer.Prepared["v1"] = PreparedMedia.VideoFile([4, 5, 6], "video/webm");

        await setup.RunAsync(current, Ivan);

        Assert.Equal(2, setup.Llm.Requests.Count);
        var retry = setup.Llm.Requests[1];
        Assert.DoesNotContain("video_url", retry, StringComparison.Ordinal);
        // Видео исправно, просто запрос с ним не влез: оно описано как не приложенное, а не как сломанное
        var text = LastUserText(retry);
        Assert.DoesNotContain("не смог открыть", text, StringComparison.Ordinal);
        Assert.Contains("[видео: Описание ещё готовится, разглядеть не успели.]", text, StringComparison.Ordinal);
        Assert.Equal("Видео пока не разглядел", Assert.Single(setup.Telegram.Sent).Text);
    }

    [Fact]
    public async Task HugeToolResult_DoesNotPushRequestWithVideoOverServerLimit()
    {
        // Лимит тела vLLM: 32 МиБ. Видео занимает весь бюджет вложений, инструмент отдаёт 11 млн символов
        const int serverLimit = 33_554_432;
        var sizes = new List<int>();
        var hugeResult = new string('x', 11_000_000);
        using var setup = new Setup(
            (_, body) =>
            {
                var size = Encoding.UTF8.GetByteCount(body);
                lock (sizes)
                {
                    sizes.Add(size);
                }

                if (size > serverLimit)
                {
                    return FakeLlmServer.ErrorResponse(HttpStatusCode.BadRequest, "Failed to buffer the request body: length limit exceeded");
                }

                return body.Contains("\"role\":\"tool\"", StringComparison.Ordinal)
                    ? FakeLlmServer.TextResponse("На видео кот, а модель - тестовая")
                    : FakeLlmServer.ToolCallResponse("get_model_info");
            },
            modelInfoTool: AIFunctionFactory.Create(() => hugeResult, "get_model_info", "Модель"));
        var video = Media(DbMediaKind.Video, "v1", 17 * MegaByte);
        var current = setup.AddMessage(10, Ivan, null, 0, media: video);
        current.Caption = "Альфа, что на видео и какая у тебя модель?";
        setup.Preparer.Prepared["v1"] = PreparedMedia.VideoFile(new byte[17 * MegaByte], "video/mp4");

        await setup.RunAsync(current, Ivan);

        Assert.Equal(2, sizes.Count);
        Assert.All(sizes, static size => Assert.True(size < serverLimit, $"request body {size} bytes"));
        // Второй раунд: видео на месте, результат инструмента обрезан с пометкой
        var second = setup.Llm.Requests[1];
        Assert.Contains("video_url", second, StringComparison.Ordinal);
        Assert.Contains("[Результат инструмента обрезан", second, StringComparison.Ordinal);
        Assert.Equal("[🛠️x1]\nНа видео кот, а модель - тестовая", Assert.Single(setup.Telegram.Sent).Text);
    }

    [Fact]
    public async Task UnsupportedAttachment_KeepsItsMetadataInRequest()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Открыть файл не могу"));
        var document = new DbChatMessageMedia
        {
            Order = 1,
            Kind = DbMediaKind.Document,
            FileUniqueId = "doc",
            FileName = "report.pdf",
            MimeType = "application/pdf",
            FileSize = 1258291,
            Status = DbMediaRecognitionStatus.Unsupported,
            ShortDescription = "содержимое недоступно, известны только метаданные: файл «report.pdf», тип application/pdf, размер 1,2 МБ"
        };
        var current = setup.AddMessage(10, Ivan, null, 0, media: document);
        current.Caption = "Альфа, что в отчёте?";

        await setup.RunAsync(current, Ivan);

        var text = LastUserText(Assert.Single(setup.Llm.Requests));
        Assert.Contains("[файл: содержимое недоступно, известны только метаданные: файл «report.pdf», тип application/pdf, размер 1,2 МБ]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("не поддерживается", text, StringComparison.Ordinal);
        Assert.Empty(setup.Preparer.Requested);
    }

    [Fact]
    public async Task LlmFailure_RefundsQuotaAndReportsError()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.ErrorResponse(HttpStatusCode.InternalServerError, "engine is dead"));
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal(1, setup.Limits.Consumed);
        Assert.Equal(1, setup.Limits.Refunded);
        var error = Assert.Single(setup.Telegram.Sent);
        Assert.Contains("engine is dead", error.Text, StringComparison.Ordinal);
        Assert.Equal(10, error.ReplyToMessageId);
    }

    [Fact]
    public async Task HttpRequestTimeout_AnswersWithTimeoutMessage()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("never"), TimeSpan.FromMilliseconds(300));
        setup.Llm.Hang = true;
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);

        await setup.RunAsync(current, Ivan);

        // Таймаут одного HTTP-запроса - тоже таймаут: понятный ответ, а не текст исключения клиента
        var sent = Assert.Single(setup.Telegram.Sent);
        Assert.StartsWith("⏱ Не дождался ответа от модели", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("timeout", sent.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10, sent.ReplyToMessageId);
        Assert.Equal(1, setup.Limits.Refunded);
    }

    [Fact]
    public async Task HttpRequestTimeoutAfterFailedAttempt_AnswersWithTimeoutMessage()
    {
        // Первая попытка - ошибка соединения, повтор - таймаут: политика повторов отдаёт обе
        // ошибки вместе, в AggregateException
        using var setup = new Setup(
            static (index, _) => index == 0
                ? throw new HttpRequestException("Connection refused (192.168.1.20:8000)")
                : FakeLlmServer.TextResponse("never"),
            TimeSpan.FromMilliseconds(300),
            new LlmRetryPolicy(1, TimeSpan.FromMilliseconds(10), null));
        setup.Llm.HangOn = static index => index == 1;
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal(2, setup.Llm.Requests.Count);
        var sent = Assert.Single(setup.Telegram.Sent);
        Assert.StartsWith("⏱ Не дождался ответа от модели", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("192.168.1.20", sent.Text, StringComparison.Ordinal);
        Assert.Equal(1, setup.Limits.Refunded);
    }

    [Fact]
    public async Task Shutdown_ThrowsImmediatelyWithoutFallbacksAndRefunds()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("never"));
        setup.Llm.Hang = true;
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => setup.RunUntilCancelledAsync(current, Ivan, stopping.Token));

        Assert.Empty(setup.Telegram.Calls);
        Assert.Equal(1, setup.Limits.Refunded);
    }

    [Fact]
    public async Task DeletedReplyTarget_DropsAnswerSilentlyAndRefunds()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Дорогой ответ"));
        setup.Telegram.Fail = static _ => "Bad Request: message to be replied not found";
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Single(setup.Telegram.Calls);
        Assert.Equal(1, setup.Limits.Refunded);
    }

    [Fact]
    public async Task ReasoningLeftInAnswer_IsNotSentToChat()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Reviewing the attached animated sticker before responding.</think:opensource>А, так это лисёнок!"));
        var current = setup.AddMessage(10, Ivan, "Альфа, кто на стикере?", 0);

        await setup.RunAsync(current, Ivan);

        var sent = Assert.Single(setup.Telegram.Sent);
        Assert.StartsWith("А, так это лисёнок", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Reviewing", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("think", sent.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_HasStableSystemPromptAndTimeAtTheEnd()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Привет"));
        var current = setup.AddMessage(10, Ivan, "Альфа, который час?", 0);

        await setup.RunAsync(current, Ivan);

        using var document = JsonDocument.Parse(Assert.Single(setup.Llm.Requests));
        var root = document.RootElement;
        // MaxOutputTokens больше не задаётся - сервер работает на своих умолчаниях
        Assert.False(root.TryGetProperty("max_completion_tokens", out _));
        var messages = root.GetProperty("messages");
        Assert.DoesNotContain("2026-12-04", messages[0].GetProperty("content").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("[Текущие дата и время по UTC: 2026-12-04 10:15]", messages[messages.GetArrayLength() - 1].GetProperty("content").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NextRequest_StartsLikePreviousOneUpToWhatBelongedOnlyToThatAnswer()
    {
        // Всё, что бывает в запросе только ради одного ответа, - в первом из них сразу: ветка
        // реплаев старше окна, персональная просьба, приложенная картинка из истории и время
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("На картинке кот"));
        setup.Storage.WindowStart = 100;
        setup.AddMessage(5, Ivan, "Начало ветки: чей это кот?", -600);
        var picture = Media(DbMediaKind.Photo, "p1");
        picture.Status = DbMediaRecognitionStatus.Ready;
        picture.ShortDescription = "Рыжий кот спит на клавиатуре";
        setup.AddMessage(100, Maria, "Доброе утро", -30);
        var replied = setup.AddMessage(101, Maria, null, -29, replyTo: 5, threadId: 5, media: picture);
        setup.AddMessage(102, Ivan, "Хвост истории", -28);
        setup.Preparer.Prepared["p1"] = PreparedMedia.Image([1, 2, 3], "image/png");
        setup.Prompts.UserPrompt = "Отвечай по-пиратски";
        var first = setup.AddMessage(103, Ivan, "Альфа, что на картинке?", -5, replyTo: 101, threadId: 5);

        await setup.RunAsync(first, Ivan, replyTo: replied, threadId: 5);

        Assert.Single(setup.Storage.History, static x => x.IsLlmReplyToMessage).Date = Now.AddMinutes(-4);
        setup.Prompts.UserPrompt = null;
        var second = setup.AddMessage(9000, Maria, "Альфа, а мне?", 30);
        await setup.RunAsync(second, Maria);

        Assert.Equal(2, setup.Llm.Requests.Count);
        var before = Flatten(setup.Llm.Requests[0]);
        var after = Flatten(setup.Llm.Requests[1]);
        // В первом запросе своё есть, и всё оно - после истории
        var ownPart = before.IndexOf(ChatTranscriptFormat.ThreadStartNote, StringComparison.Ordinal);
        Assert.True(before.IndexOf("Хвост истории", StringComparison.Ordinal) < ownPart);
        Assert.True(ownPart < before.IndexOf("Отвечай по-пиратски", StringComparison.Ordinal));
        Assert.True(ownPart < before.IndexOf("<media>", StringComparison.Ordinal));
        // Готовое описание в истории не подменяется ссылкой на приложенную картинку
        Assert.Contains("[картинка: Рыжий кот спит на клавиатуре]", before[..ownPart], StringComparison.Ordinal);
        // До этого места второй запрос совпадает с первым буква в букву - дальше идёт уже новое
        Assert.StartsWith(before[..ownPart], after, StringComparison.Ordinal);
        Assert.Contains("Альфа, что на картинке?", after[ownPart..], StringComparison.Ordinal);
        Assert.Contains("<assistant>На картинке кот<user>", after[ownPart..], StringComparison.Ordinal);
        Assert.DoesNotContain("Отвечай по-пиратски", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplyThread_BringsBackItsEarlierMessages()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Горы"));
        setup.Storage.ContextWindow = 5;
        setup.AddMessage(5, Ivan, "Начало ветки: куда едем в отпуск?", -60);
        setup.AddMessage(6, Maria, "Предлагаю горы", -59, replyTo: 5, threadId: 5);
        for (var i = 0; i < 10; i++)
        {
            setup.AddMessage(30 + i, Maria, $"Офтоп номер {i}", -30 + i);
        }

        var current = setup.AddMessage(50, Ivan, "Альфа, так куда в итоге?", 0, replyTo: 6, threadId: 5);

        await setup.RunAsync(current, Ivan, threadId: 5);

        var conversation = AllText(Assert.Single(setup.Llm.Requests));
        Assert.Contains(ChatTranscriptFormat.ThreadStartNote, conversation, StringComparison.Ordinal);
        Assert.Contains("Начало ветки: куда едем в отпуск?", conversation, StringComparison.Ordinal);
        Assert.Contains("Предлагаю горы", conversation, StringComparison.Ordinal);
        Assert.Contains(ChatTranscriptFormat.ThreadEndNote, conversation, StringComparison.Ordinal);
        Assert.DoesNotContain("Офтоп номер 0", conversation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DenseReplyThread_BringsBackMessagesThatFellOutOfTheWindow()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Решили ехать на Алтай"));
        setup.Storage.ContextWindow = 40;
        setup.AddMessage(5, Ivan, "Корень ветки: куда едем в отпуск?", -600);
        DbChatMessage? last = null;
        for (var i = 0; i < 100; i++)
        {
            last = setup.AddMessage(100 + i, i % 2 == 0 ? Maria : Ivan, $"Ветка-{100 + i}", -300 + i, replyTo: 99 + i, threadId: 5);
        }

        var current = setup.AddMessage(300, Ivan, "Альфа, что решили?", 0, replyTo: 199, threadId: 5);

        await setup.RunAsync(current, Ivan, replyTo: last, threadId: 5);

        // Окно истории - сообщения 160..199, все из ветки. Догружаются корень и сообщения ветки,
        // выпавшие из окна прямо перед ним, - а не то, что модель и так видит
        var conversation = AllText(Assert.Single(setup.Llm.Requests));
        Assert.Contains(ChatTranscriptFormat.ThreadStartNote, conversation, StringComparison.Ordinal);
        Assert.Contains("Корень ветки: куда едем в отпуск?", conversation, StringComparison.Ordinal);
        Assert.Contains("#130 | ", conversation, StringComparison.Ordinal);
        Assert.Contains("#159 | ", conversation, StringComparison.Ordinal);
        Assert.DoesNotContain("#129 | ", conversation, StringComparison.Ordinal);
        Assert.Contains(ChatTranscriptFormat.ThreadEndNote, conversation, StringComparison.Ordinal);
        Assert.Single(AllIndexes(conversation, "#160 | "));
        Assert.Single(AllIndexes(conversation, "#199 | "));
        // Сначала окно истории, ранние сообщения ветки - после него, между своими пометками
        var threadStart = conversation.IndexOf(ChatTranscriptFormat.ThreadStartNote, StringComparison.Ordinal);
        Assert.True(conversation.IndexOf("#160 | ", StringComparison.Ordinal) < threadStart);
        Assert.True(threadStart < conversation.IndexOf("#130 | ", StringComparison.Ordinal));
        Assert.True(conversation.IndexOf("#159 | ", StringComparison.Ordinal) < conversation.IndexOf(ChatTranscriptFormat.ThreadEndNote, StringComparison.Ordinal));
    }

    [Fact]
    public async Task LimitExceeded_EphemeralNoticeStaysInHistoryAsServiceNote()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Отвечаю Марии"));
        setup.Limits.Allowed = false;
        var first = setup.AddMessage(10, Ivan, "Альфа, ещё вопрос", -2);

        await setup.RunAsync(first, Ivan);

        var notice = Assert.Single(setup.Telegram.Calls);
        Assert.Equal("sendPhoto", notice.Method);
        Assert.Equal(10, notice.ReplyToMessageId);
        Assert.Empty(setup.Llm.Requests);
        var stored = Assert.Single(setup.Storage.History, static x => x.IsEphemeral);
        Assert.Equal(Ivan.Id, stored.EphemeralReceiverUserId);

        setup.Limits.Allowed = true;
        stored.Date = Now.AddMinutes(-1);
        var second = setup.AddMessage(11, Maria, "Альфа, а мне?", 0);
        await setup.RunAsync(second, Maria);

        using var document = JsonDocument.Parse(Assert.Single(setup.Llm.Requests));
        var roles = document.RootElement.GetProperty("messages").EnumerateArray().Select(static x => x.GetProperty("role").GetString()).ToArray();
        Assert.Equal(["system", "user"], roles);
        var text = LastUserText(setup.Llm.Requests[0]);
        // Бот видит и картинку, которую показал вместе с отказом: её описание известно заранее
        Assert.Contains(
            "скрытое служебное сообщение бота, его видел только Иван (@ivan), остальные участники - нет: «❌ Превышен лимит сообщений»; к нему приложено вложение - картинка: " + EmbeddedResources.Stop.Description + "]",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("#0 ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuotedMessages_AreLimited()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Ок"));
        for (var i = 0; i < 100; i++)
        {
            setup.AddMessage(1000 + i, Maria, $"Ответ на старое {i}", -100 + i, replyTo: 100 + i);
        }

        var current = setup.AddMessage(5000, Ivan, "Альфа, что тут было?", 0);

        await setup.RunAsync(current, Ivan);

        var requested = Assert.Single(setup.Storage.SelectedMessageIds);
        Assert.Equal(40, requested.Length);
        // Берутся цели самых свежих реплаев
        Assert.Contains(199, requested);
        Assert.DoesNotContain(100, requested);
    }

    [Fact]
    public async Task HugeVideo_IsNotDownloadedButThumbnailIsShown()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Вижу превью"));
        var huge = Media(DbMediaKind.Video, "v-huge", 30 * MegaByte);
        huge.ThumbnailFileId = "thumb";
        var noThumbnail = Media(DbMediaKind.Video, "v-huge-2", 30 * MegaByte);
        var current = setup.AddMessage(10, Ivan, null, 0, media: huge);
        current.Caption = "Альфа, что на видео?";
        var replied = setup.AddMessage(9, Maria, null, -1, media: noThumbnail);
        setup.Preparer.Prepared["thumb"] = PreparedMedia.ThumbnailImage([7, 8, 9], "image/jpeg");

        await setup.RunAsync(current, Ivan, replyTo: replied);

        // Основной файл не качался вовсе: подготовщик получил вложение только с превью
        var requested = Assert.Single(setup.Preparer.Requested);
        Assert.Null(requested.DownloadFileId);
        Assert.Equal("thumb", requested.ThumbnailFileId);
        var text = LastUserText(Assert.Single(setup.Llm.Requests));
        Assert.Contains("только один статический кадр-превью", text, StringComparison.Ordinal);
    }

    private static DbChatMessageMedia Media(DbMediaKind kind, string fileId, long? fileSize = 1024)
    {
        return new()
        {
            Order = 1,
            Kind = kind,
            FileUniqueId = fileId,
            DownloadFileId = fileId,
            FileSize = fileSize,
            IsAnimated = kind is DbMediaKind.Video or DbMediaKind.Animation,
            Status = DbMediaRecognitionStatus.Pending
        };
    }

    /// <summary>
    ///     Запрос одной строкой в том порядке, в каком его читает модель; вложение - меткой.
    /// </summary>
    private static string Flatten(string body)
    {
        using var document = JsonDocument.Parse(body);
        var builder = new StringBuilder();
        foreach (var message in document.RootElement.GetProperty("messages").EnumerateArray())
        {
            builder.Append('<').Append(message.GetProperty("role").GetString()).Append('>');
            var content = message.GetProperty("content");
            if (content.ValueKind is JsonValueKind.String)
            {
                builder.Append(content.GetString());
                continue;
            }

            foreach (var part in content.EnumerateArray())
            {
                builder.Append(part.TryGetProperty("text", out var text) ? text.GetString() : "<media>");
            }
        }

        return builder.ToString();
    }

    private static string LastUserText(string body)
    {
        using var document = JsonDocument.Parse(body);
        var messages = document.RootElement.GetProperty("messages");
        var last = messages[messages.GetArrayLength() - 1].GetProperty("content");
        return last.ValueKind is JsonValueKind.String
            ? last.GetString()!
            : string.Concat(last.EnumerateArray().Where(static x => x.GetProperty("type").GetString() == "text").Select(static x => x.GetProperty("text").GetString()));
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

    private static string AllText(string body)
    {
        using var document = JsonDocument.Parse(body);
        return string.Join(
            Environment.NewLine,
            document.RootElement.GetProperty("messages").EnumerateArray().Select(static x => x.GetProperty("content").ValueKind is JsonValueKind.String
                ? x.GetProperty("content").GetString()
                : x.GetProperty("content").GetRawText()));
    }

    [Fact]
    public async Task CjkGuard_PlainRequest_AsksServerToBanCjkInTheAnswer()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Это карикатура на оргструктуры"), cjkGuard: true);
        var current = setup.AddMessage(10, Ivan, "Альфа, что тут?", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal("ban", CjkArgument(Assert.Single(setup.Llm.Requests)));
    }

    [Theory]
    [InlineData("Альфа, переведи на китайский: «Доброе утро»")]
    [InlineData("Альфа, как по-японски «спасибо»?")]
    [InlineData("Альфа, что значит 塞翁失马?")]
    [InlineData("Альфа, перепиши иероглифы с картинки")]
    public async Task CjkGuard_RequestInvolvingCjk_LeavesCjkAllowed(string text)
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("早上好"), cjkGuard: true);
        var current = setup.AddMessage(10, Ivan, text, 0);

        await setup.RunAsync(current, Ivan);

        Assert.Null(CjkArgument(Assert.Single(setup.Llm.Requests)));
    }

    [Fact]
    public async Task CjkGuard_ReplyToChineseText_LeavesCjkAllowed()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("«Я сегодня устал»"), cjkGuard: true);
        var replied = setup.AddMessage(9, Maria, "我今天很累", -2);
        var current = setup.AddMessage(10, Ivan, "Альфа, переведи", 0, replyTo: 9);

        await setup.RunAsync(current, Ivan, replyTo: replied);

        Assert.Null(CjkArgument(Assert.Single(setup.Llm.Requests)));
    }

    [Fact]
    public async Task CjkGuard_PersonalPromptAskingForJapanese_LeavesCjkAllowed()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("こんにちは"), cjkGuard: true);
        setup.Prompts.UserPrompt = "Отвечай мне по-японски";
        var current = setup.AddMessage(10, Ivan, "Альфа, привет", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Null(CjkArgument(Assert.Single(setup.Llm.Requests)));
    }

    [Fact]
    public async Task CjkGuard_RequestWithAttachedPicture_KeepsBanInMultimodalRequest()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("На картинке кот"), cjkGuard: true);
        var current = setup.AddMessage(10, Ivan, null, 0, media: Media(DbMediaKind.Photo, "p1"));
        current.Caption = "Альфа, что тут?";
        setup.Preparer.Prepared["p1"] = PreparedMedia.Image([1, 2, 3], "image/png");

        await setup.RunAsync(current, Ivan);

        var request = Assert.Single(setup.Llm.Requests);
        Assert.Contains("image_url", request, StringComparison.Ordinal);
        Assert.Equal("ban", CjkArgument(request));
    }

    [Fact]
    public async Task CjkGuard_BanStaysInEveryToolCallRound()
    {
        using var setup = new Setup(static (index, _) => index == 0
            ? FakeLlmServer.ToolCallResponse("get_model_info")
            : FakeLlmServer.TextResponse("Я работаю на тестовой модели"), cjkGuard: true);
        var current = setup.AddMessage(10, Ivan, "Альфа, на какой ты модели?", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal(2, setup.Llm.Requests.Count);
        Assert.All(setup.Llm.Requests, static request => Assert.Equal("ban", CjkArgument(request)));
    }

    [Fact]
    public async Task CjkGuardOff_SendsNoBan()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Ответ"));
        var current = setup.AddMessage(10, Ivan, "Альфа, что тут?", 0);

        await setup.RunAsync(current, Ivan);

        Assert.DoesNotContain("vllm_xargs", Assert.Single(setup.Llm.Requests), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolLoopLimit_ChatGetsAnswerInsteadOfRawToolCall()
    {
        // Прод, 14.12: модель восемь раундов подряд перебирает хэши через web_fetch_exa. На девятом
        // запросе инструментов уже нет, и сервер модели вызов не разбирает. Пока модель не знает,
        // что инструменты кончились, она пишет очередной вызов разметкой Hy4 - и та уходила в чат.
        // Зная это, модель отвечает, но бывает, что потом закрывает ответ тегом рассуждений и всё
        // равно начинает вызов: его обрывает стоп-последовательность - фейк режет вывод, как vLLM
        const string answer = "Перебрал восемь вариантов, хэша на AA не нашёл.";
        const string rawToolCall =
            "<tool_calls:opensource><tool_call:opensource>web_fetch_exa<arg_key:opensource>urls</arg_key:opensource>"
            + "<arg_value:opensource>[\"https://api.hashify.net/hash/sha256/hex?value=klod98-601\"]</arg_value:opensource>"
            + "</tool_call:opensource></tool_calls:opensource>";
        var fetch = AIFunctionFactory.Create(static (string[] urls) => "{\"Digest\":\"ab12\"}", "web_fetch_exa", "Загрузить страницы");
        using var setup = new Setup(
            static (_, body) => HasTools(body)
                ? FakeLlmServer.ToolCallResponse("web_fetch_exa", """{"urls":["https://api.hashify.net/hash/sha256/hex?value=1"]}""")
                : FakeLlmServer.TextResponse(CutAtStop(body, body.Contains(LlmChatPipeline.ToolsWithdrawnNotice, StringComparison.Ordinal)
                    ? answer + "</think:opensource>" + rawToolCall
                    : rawToolCall)),
            extraTools: [fetch]);
        var current = setup.AddMessage(10, Ivan, "Альфа, напиши стих, чтобы sha256 заканчивался на AA", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal(LlmChatPipeline.MaxToolIterations + 1, setup.Llm.Requests.Count);
        Assert.Equal($"[🛠️x{LlmChatPipeline.MaxToolIterations}]\n{answer}", Assert.Single(setup.Telegram.Sent).Text);
    }

    [Fact]
    public async Task ToolCalls_AnswerStartsWithTheirCount()
    {
        using var setup = new Setup(static (index, _) => index < 3
            ? FakeLlmServer.ToolCallResponse("get_model_info")
            : FakeLlmServer.TextResponse("Я работаю на тестовой модели"));
        var current = setup.AddMessage(10, Ivan, "Альфа, на какой ты модели?", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal("[🛠️x3]\nЯ работаю на тестовой модели", Assert.Single(setup.Telegram.Sent).Text);
    }

    [Fact]
    public async Task ToolCallsMark_WrittenByModelItself_DoesNotReachChat()
    {
        // Инструментов модель не вызывала, а отметку написала: в чате она соврала бы
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("[🛠️x2] Сейчас −5 °C"));
        var current = setup.AddMessage(10, Ivan, "Альфа, какая погода?", 0);

        await setup.RunAsync(current, Ivan);

        Assert.Equal("Сейчас −5 °C", Assert.Single(setup.Telegram.Sent).Text);
    }

    [Fact]
    public async Task ToolCallsMark_ModelSeesItInQuoteButNotInItsOwnReply()
    {
        using var setup = new Setup(static (_, _) => FakeLlmServer.TextResponse("Столько раз я вызывал инструменты"));
        setup.AddMessage(8, Ivan, "Альфа, какая погода?", -3);
        var answer = setup.AddMessage(9, Self, "[🛠️x2]\nСейчас −5 °C", -2, replyTo: 8);
        answer.IsLlmReplyToMessage = true;
        var current = setup.AddMessage(10, Ivan, "Альфа, а что за x2 в начале?", 0, replyTo: 9);

        await setup.RunAsync(current, Ivan, replyTo: answer);

        var request = Flatten(Assert.Single(setup.Llm.Requests));
        Assert.Contains("<assistant>Сейчас −5 °C<user>", request, StringComparison.Ordinal);
        Assert.Contains("↳ в ответ на твоё сообщение #9: «[🛠️x2] Сейчас −5 °C»", request, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Вывод модели так, как его отдаст сервер со стоп-последовательностями запроса: до первой из них.
    /// </summary>
    private static string CutAtStop(string requestJson, string output)
    {
        using var document = JsonDocument.Parse(requestJson);
        if (!document.RootElement.TryGetProperty("stop", out var stop))
        {
            return output;
        }

        var cut = output.Length;
        foreach (var sequence in stop.EnumerateArray())
        {
            var index = output.IndexOf(sequence.GetString()!, StringComparison.Ordinal);
            if (index >= 0 && index < cut)
            {
                cut = index;
            }
        }

        return output[..cut];
    }

    private static bool HasTools(string requestJson)
    {
        using var document = JsonDocument.Parse(requestJson);
        return document.RootElement.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
    }

    private static string? CjkArgument(string requestJson)
    {
        using var document = JsonDocument.Parse(requestJson);
        return document.RootElement.TryGetProperty("vllm_xargs", out var xargs) && xargs.TryGetProperty("cjk", out var cjk)
            ? cjk.GetString()
            : null;
    }

    private sealed class Setup : IDisposable
    {
        private readonly MultimodalChatClient _multimodal;
        private readonly IChatClient _pipeline;

        /// <param name="respond">Ответы сервера модели по номеру запроса и его телу.</param>
        /// <param name="networkTimeout">Таймаут одного HTTP-запроса к модели.</param>
        /// <param name="retryPolicy">Политика повторов клиента модели; по умолчанию без повторов.</param>
        /// <param name="modelInfoTool">Инструмент <c>get_model_info</c>.</param>
        /// <param name="cjkGuard">Просить сервер модели не пускать CJK-токены в ответ.</param>
        /// <param name="extraTools">Инструменты помимо <c>get_model_info</c>.</param>
        public Setup(
            Func<int, string, HttpResponseMessage?> respond,
            TimeSpan? networkTimeout = null,
            PipelinePolicy? retryPolicy = null,
            AIFunction? modelInfoTool = null,
            bool cjkGuard = false,
            IEnumerable<AITool>? extraTools = null)
        {
            Llm = new(respond);
            _multimodal = new(Llm.CreateClient(networkTimeout, retryPolicy).GetChatClient(FakeLlmServer.Model).AsIChatClient(), false);
            // Тот же tool-loop, что собирает Program.cs
            var tools = new List<AITool>
            {
                modelInfoTool ?? AIFunctionFactory.Create(static () => "{}", "get_model_info", "Модель")
            };
            tools.AddRange(extraTools ?? []);
            _pipeline = LlmChatPipeline.Create(_multimodal, () => tools, NullLoggerFactory.Instance);
            var pipeline = _pipeline;
            var delivery = new LlmResponseDelivery(
                Telegram.CreateClient(),
                new PassThroughConverter(),
                Storage,
                NullLogger<LlmResponseDelivery>.Instance,
                TimeSpan.Zero);
            var capabilities = LlmCapabilitiesConfiguration.Convert(new LlmCapabilitiesOptions
            {
                Image = true,
                Video = true
            });
            Handler = new(
                new("Альфа", "Не удалось получить ответ", cjkGuard),
                new FixedTimeProvider(Now),
                pipeline,
                capabilities,
                Preparer,
                new FakeGroupTracker(),
                Prompts,
                Storage,
                Typing,
                Limits,
                delivery,
                NullLogger<DefaultLlmChatHandler>.Instance);
        }

        public FakeLlmServer Llm { get; }

        public FakeTelegramApi Telegram { get; } = new();

        public FakeMessageStorage Storage { get; } = new();

        public FakeLimits Limits { get; } = new();

        public FakePreparer Preparer { get; } = new();

        public FakeTyping Typing { get; } = new();

        public FakeSystemPrompts Prompts { get; } = new();

        public DefaultLlmChatHandler Handler { get; }

        public void Dispose()
        {
            _pipeline.Dispose();
            _multimodal.Dispose();
            Llm.Dispose();
            Telegram.Dispose();
        }

        public DbChatMessage AddMessage(int messageId, User from, string? text, int minutes, int? replyTo = null, int? threadId = null, DbChatMessageMedia? media = null)
        {
            var row = new DbChatMessage(
                messageId,
                ChatId,
                threadId,
                replyTo,
                null,
                Now.AddMinutes(minutes),
                from.Id,
                from.Username,
                from.FirstName,
                from.LastName,
                text,
                null,
                false,
                null,
                DbCustomPromptScope.None,
                null);
            if (media is not null)
            {
                row.Media.Add(media);
            }

            Storage.History.Add(row);
            return row;
        }

        public Task RunAsync(DbChatMessage row, User from, DbChatMessage? replyTo = null, int? threadId = null)
        {
            return RunCoreAsync(row, from, replyTo, threadId, TestContext.Current.CancellationToken);
        }

        /// <summary>
        ///     Запуск с отдельным токеном - как у фонового сервиса, который останавливают.
        /// </summary>
        public Task RunUntilCancelledAsync(DbChatMessage row, User from, CancellationToken stoppingToken)
        {
            return RunCoreAsync(row, from, null, null, stoppingToken);
        }

        private Task RunCoreAsync(DbChatMessage row, User from, DbChatMessage? replyTo, int? threadId, CancellationToken cancellationToken)
        {
            var message = ToMessage(row, from);
            message.MessageThreadId = threadId;
            if (replyTo is not null)
            {
                message.ReplyToMessage = ToMessage(replyTo, replyTo.FromUserId == Maria.Id ? Maria : Ivan);
            }

            var command = new ChatWithLlmCommand(message, UpdateType.Message, Self, message.Text ?? message.Caption);
            return Handler.HandleCommandAsync(command, cancellationToken);
        }

        private static Message ToMessage(DbChatMessage row, User from)
        {
            return new()
            {
                Id = row.MessageId,
                Date = row.Date,
                Chat = new()
                {
                    Id = ChatId,
                    Type = ChatType.Supergroup,
                    Title = "Test"
                },
                From = from,
                Text = row.Text,
                Caption = row.Caption
            };
        }
    }

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return new(now, TimeSpan.Zero);
        }
    }

    private sealed class PassThroughConverter : ITelegramMarkdownConverter
    {
        public string[] ConvertToPartedTelegramMarkdown(string normalMarkdown, int partLengthLimit)
        {
            return [normalMarkdown];
        }

        public string ConvertToSolidTelegramMarkdown(string normalMarkdown)
        {
            return normalMarkdown;
        }
    }
}

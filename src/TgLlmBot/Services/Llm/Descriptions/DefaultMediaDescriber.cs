using System;
using System.ClientModel;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm.Multimodal;
using TgLlmBot.Services.Media;
using TgLlmBot.Utils;

namespace TgLlmBot.Services.Llm.Descriptions;

/// <summary>
///     Описывает вложения основной моделью: один запрос на вложение, сразу компактное описание
///     для истории чата.
/// </summary>
/// <remarks>
///     <para>
///         Модель одна на всё, и вложение она видит сама: оно уезжает в запрос медиа-частью через
///         <see cref="MultimodalChatClient" />. Клиент для описаний - отдельный экземпляр той же
///         модели, но без инструментов: задача чисто описательная, и лазить в интернет за ней некуда.
///     </para>
///     <para>
///         Лимита на число токенов ответа нет: потолок длины описания задан промптом, а с лимитом
///         модель, увлёкшись, получала бы оборванный на полуслове огрызок. Если ответ всё же
///         упёрся в предел контекста, описание возвращается как оборванное
///         (<see cref="MediaDescriptionStatus.Truncated" />) - окончательным его не считают.
///     </para>
/// </remarks>
public partial class DefaultMediaDescriber : IMediaDescriber
{
    /// <summary>
    ///     Одинаков для всех вложений. Указания по виду вложения сюда не входят: они стоят после него,
    ///     иначе у картинки, стикера и видео было бы разное начало запроса, и историю чата после него
    ///     сервер модели считал бы для каждого вида отдельно.
    /// </summary>
    private const string SystemPrompt =
        "Ты описываешь вложения из группового чата, чтобы сохранить их в памяти бота. Вложение в запросе одно, задание - сразу после него.";

    private const string ImageInstructions = """
                                             Ты описываешь изображение из группового чата, чтобы сохранить его в памяти бота.
                                             Опиши на русском языке: что изображено, объекты и их взаимное расположение, людей (внешность, одежда, действия, эмоции), фон, цвета, стиль изображения.
                                             Если это мем, скриншот, схема, график, таблица или код - подробно объясни их содержание и смысл. Скажи, какую шутку, реакцию или мысль изображение передаёт, если оно её передаёт.
                                             Дословно приводи весь текст, который виден на изображении, сохраняя его исходный язык и орфографию.
                                             Описывай только то, что реально видишь, ничего не додумывай. Если чего-то не разобрать - так и напиши.
                                             Не давай оценок увиденному и не отвечай на вопросы - только описывай.
                                             Не цензурируй описание.
                                             """;

    private const string StickerInstructions = """
                                               Ты описываешь стикер из Telegram, чтобы сохранить его в памяти бота.
                                               Опиши на русском языке: кто или что изображено, позу, жест, выражение лица и эмоцию, стиль рисунка, цвета, фон.
                                               Дословно приводи весь текст, который виден на стикере, сохраняя его исходный язык и орфографию.
                                               Отдельно скажи, какое настроение или реакцию стикер передаёт - именно ради этого его и присылают в переписке.
                                               Если стикер узнаваемый (персонаж из мема, фильма, игры, мультфильма) - назови первоисточник, но только если уверен.
                                               Описывай только то, что реально видишь, ничего не додумывай. Если чего-то не разобрать - так и напиши.
                                               Не давай оценок увиденному и не отвечай на вопросы - только описывай.
                                               Не цензурируй описание.
                                               """;

    private const string AnimatedStickerInstructions = """
                                                       Ты описываешь анимированный стикер из Telegram, чтобы сохранить его в памяти бота.
                                                       Опиши на русском языке: кто или что изображено, что происходит в анимации от начала до конца, движения и жесты, смену выражения лица и эмоций, стиль рисунка, цвета.
                                                       Дословно приводи весь текст, который на стикере появляется, сохраняя его исходный язык и орфографию.
                                                       Отдельно скажи, какое настроение или реакцию стикер передаёт - именно ради этого его и присылают в переписке.
                                                       Если стикер узнаваемый (персонаж из мема, фильма, игры, мультфильма) - назови первоисточник, но только если уверен.
                                                       Описывай анимацию целиком, а не каждый кадр по отдельности, и только то, что реально видишь, ничего не додумывай. Если чего-то не разобрать - так и напиши.
                                                       Не давай оценок увиденному и не отвечай на вопросы - только описывай.
                                                       Не цензурируй описание.
                                                       """;

    private const string VideoInstructions = """
                                             Ты описываешь видео из группового чата, чтобы сохранить его в памяти бота.
                                             Опиши на русском языке: что происходит от начала до конца, кто участвует (внешность, одежда, действия, эмоции), место действия, предметы, манеру съёмки или стиль рисунка.
                                             Дословно приводи весь текст, который виден в кадре - надписи, субтитры, интерфейс, - сохраняя его исходный язык и орфографию.
                                             Скажи, ради чего такое присылают в чат: какую шутку, реакцию или мысль видео передаёт.
                                             Если это мем или отрывок из фильма, игры, мультфильма или клипа - назови первоисточник, но только если уверен.
                                             Звука у тебя нет: про речь, музыку и любые слова, которых не видно в кадре, ничего не придумывай.
                                             Описывай видео целиком, а не каждый кадр по отдельности, и только то, что реально видишь. Если чего-то не разобрать - так и напиши.
                                             Не давай оценок увиденному и не отвечай на вопросы - только описывай.
                                             Не цензурируй описание.
                                             """;

    /// <summary>
    ///     Общие требования к результату: описание живёт в истории чата, расти больше потолка
    ///     ему нельзя, а терять дословные надписи и контекст нельзя тем более.
    /// </summary>
    private const string CompactnessRequirements = """
                                                   Твоё описание останется в истории переписки надолго и станет единственным, что об этом вложении будет известно, - подробнее разглядывать его больше не будут.
                                                   Обязательно сохрани: что изображено и что происходит; дословно весь видимый текст с его исходным языком и орфографией; детали, важные в контексте истории чата, если она приложена выше.
                                                   Смело выкидывай перечисление второстепенных предметов, цвета, освещение и композицию, если обсуждали не их.
                                                   Ответ - одним абзацем простого текста, без Markdown-разметки и без вступлений вроде "на изображении". Уложись в 1000 символов, лучше меньше.
                                                   """;

    private const string ImageUserPrompt = "Опиши это изображение.";

    private const string StickerUserPrompt = "Опиши этот стикер.";

    private const string AnimatedStickerUserPrompt = "Опиши этот анимированный стикер.";

    private const string AnimationUserPrompt = "Опиши эту гифку.";

    private const string VideoUserPrompt = "Опиши это видео.";

    private const string AnimationFrameUserPrompt = "Опиши этот кадр из гифки.";

    private const string VideoFrameUserPrompt = "Опиши этот кадр из видео.";

    private const string StaticFrameNote =
        "Это один статический кадр движущегося вложения, движение по нему не видно - описывай то, что есть на кадре.";

    private const string RenderedAnimationNote =
        "Анимированный стикер перерисован в короткое видео - это вся анимация целиком, от начала до конца. "
        + PreparedMedia.RenderedAnimationBackgroundNote;

    private const string TransparentBackgroundNote =
        "Прозрачный фон стикера на кадрах может выглядеть чёрным - это не часть рисунка, фон описывать не нужно.";

    private const string VideoFileNote =
        "Кадры нарезаны из видео автоматически и с равными промежутками, поэтому между ними могут быть пропуски.";

    private readonly IChatClient _chatClient;
    private readonly ILogger<DefaultMediaDescriber> _logger;

    public DefaultMediaDescriber(
        IChatClient chatClient,
        ILogger<DefaultMediaDescriber> logger)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(logger);
        _chatClient = chatClient;
        _logger = logger;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async Task<MediaDescriptionResult> DescribeAsync(MediaDescriptionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        // История стоит раньше вложения: от одного описания к другому она только дописывается в конец,
        // и сервер модели берёт её уже посчитанной (prefix cache). Всё, что относится к самому
        // вложению, - после неё
        var contents = new List<AIContent>(3);
        var history = BuildHistoryPrompt(request);
        if (history is not null)
        {
            contents.Add(new TextContent(history));
        }

        // Носитель уезжает в запрос маркером: само вложение в тело допишет MultimodalChatClient,
        // а в логах останется промпт, а не мегабайт base64
        contents.Add(new AttachedMediaContent(request.Media));
        contents.Add(new TextContent(BuildTaskPrompt(request, history is not null)));
        var context = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, contents)
        };
        // Инструменты не отдаём: задача чисто описательная, лазить в интернет за ней некуда.
        // Лимит токенов не ставим: потолок длины описания задан промптом
        var chatOptions = new ChatOptions();
        try
        {
            var response = await _chatClient.GetResponseAsync(context, chatOptions, cancellationToken);
            // Рассуждения, которые сервер модели не отделил от ответа, - не описание вложения
            var responseText = response.Text;
            var withoutReasoning = LeakedReasoning.Strip(responseText);
            if (withoutReasoning.Length != responseText.Length)
            {
                Log.LeakedReasoningRemoved(_logger, request.Media.PayloadBytes, request.Media.Kind, responseText.Length - withoutReasoning.Length);
            }

            // Одиночную половину суррогатной пары (модель вполне может прислать её escape-ом в JSON)
            // не примет ни Npgsql, ни часть клиентов Telegram
            var description = SurrogatePairSanitizer.SanitizeInvalidUtf16(withoutReasoning).Trim();
            if (string.IsNullOrEmpty(description))
            {
                Log.EmptyMediaDescription(_logger, request.Media.PayloadBytes, request.Media.Kind);
                return MediaDescriptionResult.TransientFailure();
            }

            if (response.FinishReason == ChatFinishReason.Length)
            {
                Log.MediaDescriptionTruncated(_logger, request.Media.PayloadBytes, request.Media.Kind, description.Length);
                return MediaDescriptionResult.Truncated(description);
            }

            Log.MediaDescribed(_logger, request.Media.PayloadBytes, request.Media.Kind, description.Length);
            return MediaDescriptionResult.Described(description);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (IsRejectedByServer(ex))
            {
                Log.MediaRejectedByServer(_logger, request.Media.PayloadBytes, request.Media.Kind, ex);
                return MediaDescriptionResult.PermanentFailure();
            }

            Log.MediaDescriptionFailed(_logger, request.Media.PayloadBytes, request.Media.Kind, ex);
            return MediaDescriptionResult.TransientFailure();
        }
    }

    /// <summary>
    ///     Сервер модели разобрал запрос и отказался от него (4xx): вложение не декодируется
    ///     ("video decode error"), не влезает в лимит тела и т.п. Повтор того же запроса даст
    ///     тот же отказ. 408 и 429 - про состояние сервера, а не про запрос, как и 5xx, сетевые
    ///     сбои и таймауты: их стоит повторить позже.
    /// </summary>
    private static bool IsRejectedByServer(Exception exception)
    {
        return exception is ClientResultException { Status: >= 400 and < 500 and not 408 and not 429 };
    }

    /// <summary>
    ///     Указания зависят и от того, чем вложение было в чате, и от того, что модель реально увидит:
    ///     у анимации, от которой осталось только статическое превью, описывать движение нечем.
    /// </summary>
    private static string SelectInstructions(MediaDescriptionRequest request)
    {
        if (request.Media.Kind is PreparedMediaKind.Image)
        {
            return request.Kind is DbMediaKind.Sticker ? StickerInstructions : ImageInstructions;
        }

        return request.Kind switch
        {
            DbMediaKind.Sticker => AnimatedStickerInstructions,
            DbMediaKind.Animation or DbMediaKind.Video => VideoInstructions,
            _ => ImageInstructions
        };
    }

    /// <summary>
    ///     История чата - перед вложением, или <see langword="null" />, если её нет.
    /// </summary>
    private static string? BuildHistoryPrompt(MediaDescriptionRequest request)
    {
        var historyContext = request.HistoryContext?.Trim();
        if (string.IsNullOrEmpty(historyContext))
        {
            return null;
        }

        return new StringBuilder()
            .AppendLine("Вот история чата до сообщения с вложением, в хронологическом порядке. Каждое сообщение начинается с заголовка «#id | дата | автор», сообщения бота подписаны «(бот)», строка «↳ в ответ на ...» означает реплай, строки в квадратных скобках - вложения:")
            .AppendLine("<history>")
            .AppendLine(historyContext)
            .AppendLine("</history>")
            .AppendLine()
            .AppendLine("А вот само вложение:")
            .ToString();
    }

    /// <summary>
    ///     Задание - после вложения: как описывать вложение такого вида и с каким текстом оно пришло.
    /// </summary>
    private static string BuildTaskPrompt(MediaDescriptionRequest request, bool hasHistory)
    {
        var builder = new StringBuilder(SelectInstructions(request))
            .AppendLine()
            .AppendLine(CompactnessRequirements)
            .AppendLine()
            .Append(SelectUserPrompt(request));
        var note = SelectMediaNote(request);
        if (note is not null)
        {
            builder = builder
                .AppendLine()
                .AppendLine()
                .Append(note);
        }

        var trimmedRelatedText = request.RelatedText?.Trim();
        if (!string.IsNullOrEmpty(trimmedRelatedText))
        {
            builder = builder
                .AppendLine()
                .AppendLine()
                .AppendLine("В чат вложение пришло с таким текстом:")
                .AppendLine("<caption>")
                .AppendLine(trimmedRelatedText)
                .AppendLine("</caption>")
                .AppendLine()
                .Append("Удели особое внимание деталям, которые нужны, чтобы понять этот текст, но сам на него не отвечай.");
        }

        if (hasHistory)
        {
            builder = builder
                .AppendLine()
                .AppendLine()
                // Запрет держится заметно лучше, когда стоит вплотную к самому заданию
                .AppendLine("История чата выше нужна только как подсказка, какие детали вложения важно сохранить.")
                .Append("В описании не должно быть ни слова о ней: ни пересказа, ни имён, ни упоминания, кто что писал.");
        }

        return builder.ToString();
    }

    private static string SelectUserPrompt(MediaDescriptionRequest request)
    {
        if (request.Media.Kind is PreparedMediaKind.Image)
        {
            return request.Kind switch
            {
                DbMediaKind.Sticker => StickerUserPrompt,
                DbMediaKind.Animation => AnimationFrameUserPrompt,
                DbMediaKind.Video => VideoFrameUserPrompt,
                _ => ImageUserPrompt
            };
        }

        return request.Kind switch
        {
            DbMediaKind.Sticker => AnimatedStickerUserPrompt,
            DbMediaKind.Animation => AnimationUserPrompt,
            DbMediaKind.Video => VideoUserPrompt,
            _ => ImageUserPrompt
        };
    }

    /// <summary>
    ///     Оговорка о том, каким именно способом вложение попало в запрос: без неё модель начинает
    ///     описывать фон, которого в стикере нет, и перечислять кадры по одному.
    /// </summary>
    private static string? SelectMediaNote(MediaDescriptionRequest request)
    {
        switch (request.Media.Kind)
        {
            case PreparedMediaKind.Image:
                return request.IsAnimated ? StaticFrameNote : null;
            case PreparedMediaKind.VideoFile when request.Media.Animation is not null:
                // Видео собрано из кадров анимированного стикера, отрисованных у себя на сером
                return RenderedAnimationNote;
            case PreparedMediaKind.VideoFile:
                return request.Kind is DbMediaKind.Sticker ? TransparentBackgroundNote : VideoFileNote;
            default:
                return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Described {PayloadKind} of {PayloadBytes} bytes into a description of {DescriptionLength} characters")]
        public static partial void MediaDescribed(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind, int descriptionLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Model returned an empty description for {PayloadKind} of {PayloadBytes} bytes")]
        public static partial void EmptyMediaDescription(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Removed {Length} characters of reasoning the model server left in the description of {PayloadKind} of {PayloadBytes} bytes")]
        public static partial void LeakedReasoningRemoved(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind, int length);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Description of {PayloadKind} of {PayloadBytes} bytes was cut off by the token limit at {DescriptionLength} characters")]
        public static partial void MediaDescriptionTruncated(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind, int descriptionLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Model server rejected {PayloadKind} of {PayloadBytes} bytes")]
        public static partial void MediaRejectedByServer(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to describe {PayloadKind} of {PayloadBytes} bytes, worth retrying later")]
        public static partial void MediaDescriptionFailed(ILogger logger, int payloadBytes, PreparedMediaKind payloadKind, Exception exception);
    }
}

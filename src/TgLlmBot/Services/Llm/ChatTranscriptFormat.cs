using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Как сообщения чата выглядят в тексте для модели: заголовок, строка реплая, строки
///     вложений, служебные пометки. Формат один на все промпты - и на запрос ответа, и на
///     описание вложений, - чтобы модель везде читала одно и то же.
/// </summary>
/// <remarks>
///     Формат рассчитан на модель с небольшим числом параметров. Никаких числовых
///     идентификаторов, которые надо сопоставлять между сообщениями: автор написан словами
///     в заголовке каждого сообщения, а реплай сразу цитирует начало того, на что отвечают,
///     или фрагмент, который автор выделил для ответа. Id сообщения в заголовке остаётся
///     только как якорь для строки реплая.
/// </remarks>
public static partial class ChatTranscriptFormat
{
    /// <summary>
    ///     Разделитель перед сообщением, на которое бот отвечает: оно идёт последним в последнем
    ///     user-блоке вместе с хвостом истории, и без явной пометки модель отвечала бы на весь блок.
    /// </summary>
    public const string CurrentMessageMarker = "=== Новое сообщение, на которое ты отвечаешь ===";

    /// <summary>
    ///     Первая строка истории, когда первым в ней идёт ответ бота: реплики обязаны чередоваться,
    ///     и user-реплика нужна даже перед самым первым assistant-ответом.
    /// </summary>
    public const string HistoryStartNote = "[Более ранние сообщения чата в историю не попали]";

    /// <summary>
    ///     Пометка перед ранними сообщениями ветки реплаев, которые в окно истории уже не влезли.
    ///     Стоят они после истории, а не перед ней: ветка у каждого запроса своя, и перед историей
    ///     она каждый раз меняла бы её начало.
    /// </summary>
    public const string ThreadStartNote =
        "[Ниже - более ранние сообщения ветки реплаев, к которой относится новое сообщение: они старше всей переписки выше и в неё уже не попали]";

    /// <summary>
    ///     Пометка после ранних сообщений ветки: что было между ними и началом истории, модель не видит.
    /// </summary>
    public const string ThreadEndNote =
        "[Конец ранних сообщений ветки. Что писали между ними и началом переписки выше, сюда не попало]";

    /// <summary>
    ///     Начало пометки перед дополнительной просьбой, под которой пишется этот ответ
    ///     (см. <see cref="FormatAppliedCustomPrompt" />), - для системного промпта.
    /// </summary>
    public const string AppliedCustomPromptStartPrefix = "[Дополнительная просьба к этому ответу. ";

    /// <summary>
    ///     Начало пометки после дополнительной просьбы - для системного промпта.
    /// </summary>
    public const string AppliedCustomPromptEndPrefix = "[Конец дополнительной просьбы. ";

    /// <summary>
    ///     Пометка перед ответом бота, написанным без разовых просьб, - когда он идёт сразу за ответом
    ///     под просьбой и без пометки граница между ними потерялась бы.
    /// </summary>
    public const string NoCustomPromptNote = "[Следующий ответ ты писал в своём обычном стиле, без разовых просьб]";

    /// <summary>
    ///     Начало служебной строки с текущим временем - для системного промпта и для вычистки
    ///     из ответа, если модель её повторит.
    /// </summary>
    public const string CurrentTimeNotePrefix = "[Текущие дата и время по UTC: ";

    /// <summary>
    ///     Начало пометки о вложениях твоей следующей реплики (см. <see cref="FormatBotAttachmentsNote" />) -
    ///     для системного промпта и для вычистки из ответа, если модель её повторит.
    /// </summary>
    public const string BotAttachmentsNotePrefix = "[К следующему ответу ты приложил ";

    private const int ExcerptMaxLength = 160;

    /// <summary>
    ///     Потолок цитаты в строке реплая текущего сообщения. Больше 1024 символов Telegram
    ///     выделить для цитаты не даёт, так что на деле она всегда влезает целиком.
    /// </summary>
    private const int QuoteMaxLength = 1024;

    private const string TimestampFormat = "yyyy-MM-dd HH:mm";

    /// <summary>
    ///     Дата и время по UTC - в том виде, в каком они стоят и в заголовках сообщений,
    ///     и в служебной строке с текущим временем в конце запроса.
    /// </summary>
    public static string FormatTimestamp(DateTimeOffset date)
    {
        return date.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Дата и время сообщения: Telegram и база хранят их в UTC.
    /// </summary>
    public static string FormatTimestamp(DateTime date)
    {
        return FormatTimestamp(new DateTimeOffset(date.Ticks, TimeSpan.Zero));
    }

    /// <summary>
    ///     Подпись автора: "Имя Фамилия (@username)". Что из этого есть у отправителя, то и пишется.
    /// </summary>
    public static string FormatAuthor(long? userId, string? firstName, string? lastName, string? username)
    {
        var name = string.Join(' ', new[]
        {
            CleanInline(firstName),
            CleanInline(lastName)
        }.Where(static x => x.Length > 0));
        var user = CleanInline(username).TrimStart('@');
        if (name.Length is 0 && user.Length is 0)
        {
            return userId is null
                ? "неизвестный отправитель"
                : $"участник с id={userId.Value.ToString(CultureInfo.InvariantCulture)}";
        }

        if (name.Length is 0)
        {
            return $"@{user}";
        }

        return user.Length is 0 ? name : $"{name} (@{user})";
    }

    /// <summary>
    ///     Подпись бота там, где его сообщения показываются в одном тексте с остальными
    ///     (история для описателя вложений): роли в таком тексте нет, и отличать бота
    ///     от участников приходится подписью.
    /// </summary>
    public static string FormatBotParticipant(string botName)
    {
        return $"{botName} (бот)";
    }

    /// <summary>
    ///     Заголовок сообщения: "#4521 | 2026-10-09 12:34 | Имя Фамилия (@username)".
    ///     У альбома в заголовке все id его частей и число вложений.
    /// </summary>
    public static string FormatHeader(IReadOnlyList<int> messageIds, DateTime date, string author, int attachmentsCount)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        var ids = string.Join(", ", messageIds.Select(static id => $"#{id.ToString(CultureInfo.InvariantCulture)}"));
        var header = $"{ids} | {FormatTimestamp(date)} | {author}";
        return messageIds.Count > 1
            ? $"{header} | альбом из {attachmentsCount.ToString(CultureInfo.InvariantCulture)} вложений"
            : header;
    }

    /// <summary>
    ///     Строка реплая на сообщение участника: кто и что писал, видно сразу, без поиска по id.
    /// </summary>
    /// <param name="messageId">Id сообщения, на которое отвечают.</param>
    /// <param name="author">Подпись автора того сообщения.</param>
    /// <param name="excerpt">Начало того сообщения или, если <paramref name="isQuote" />, процитированный фрагмент.</param>
    /// <param name="isQuote">
    ///     Автор ответил не на всё сообщение, а на выделенный в нём фрагмент: тогда в кавычках
    ///     стоит этот фрагмент, а не начало сообщения, и строка прямо называет его цитатой.
    /// </param>
    public static string FormatReplyLine(int messageId, string author, string excerpt, bool isQuote)
    {
        return $"↳ в ответ на сообщение #{messageId.ToString(CultureInfo.InvariantCulture)} от участника {author}{QuoteMark(isQuote)}: «{excerpt}»";
    }

    /// <summary>
    ///     Строка реплая на собственное сообщение бота. Если тот ответ писался под разовой
    ///     просьбой, об этом сказано прямо здесь: цитата уезжает в промпт дословно, в обход
    ///     истории, и без пометки чужая стилистика протекла бы в текущий ответ.
    /// </summary>
    /// <param name="messageId">Id сообщения бота, на которое отвечают.</param>
    /// <param name="excerpt">Начало того сообщения или, если <paramref name="isQuote" />, процитированный фрагмент.</param>
    /// <param name="customPromptNote">Пометка о разовой просьбе, под которой писалось сообщение.</param>
    /// <param name="isQuote">Автор ответил на выделенный фрагмент сообщения, а не на всё сообщение.</param>
    public static string FormatBotReplyLine(int messageId, string excerpt, string? customPromptNote, bool isQuote)
    {
        var note = string.IsNullOrEmpty(customPromptNote) ? string.Empty : $" ({customPromptNote})";
        return $"↳ в ответ на твоё сообщение #{messageId.ToString(CultureInfo.InvariantCulture)}{note}{QuoteMark(isQuote)}: «{excerpt}»";
    }

    /// <summary>
    ///     Строка реплая на сообщение, которого в памяти бота нет: оно старше хранимой истории
    ///     или пришло до того, как бот появился в чате. Если автор ответил на выделенный фрагмент,
    ///     Telegram прислал его вместе с реплаем - и это всё, что известно о том сообщении.
    /// </summary>
    /// <param name="messageId">Id сообщения, на которое отвечают.</param>
    /// <param name="quote">Процитированный фрагмент, если автор отвечал на него.</param>
    public static string FormatUnavailableReplyLine(int messageId, string? quote)
    {
        var line = $"↳ в ответ на сообщение #{messageId.ToString(CultureInfo.InvariantCulture)} (оно не сохранилось)";
        return string.IsNullOrEmpty(quote) ? line : $"{line}{QuoteMark(true)}: «{quote}»";
    }

    /// <summary>
    ///     Строка реплая на сообщение из другого чата. Такой реплай приходит без самого сообщения,
    ///     только с цитатой из него, - её и показываем.
    /// </summary>
    public static string FormatExternalReplyLine(string quote)
    {
        return $"↳ в ответ на сообщение из другого чата{QuoteMark(true)}: «{quote}»";
    }

    /// <summary>
    ///     Эфемерное сообщение - то, что видел только один участник чата (например, «❌ Превышен лимит»
    ///     от бота). В истории оно остаётся, но служебной строкой, а не обычной репликой: остальные
    ///     участники его не видели, и модель не должна считать его сказанным в общий чат.
    /// </summary>
    /// <param name="date">Когда сообщение было показано.</param>
    /// <param name="sender">
    ///     Подпись отправителя или <see langword="null" />, если это служебное сообщение самого бота
    ///     в запросе на ответ (там бот - это "ты", и подписывать его по имени незачем).
    /// </param>
    /// <param name="receiver">Подпись участника, которому сообщение было показано, если он известен.</param>
    /// <param name="text">Текст или подпись сообщения.</param>
    /// <param name="attachments">
    ///     Вложения сообщения одной фразой каждое (см. <see cref="DescribeHistoryMedia" />): например,
    ///     картинка, которую бот показал вместе с отказом по лимиту.
    /// </param>
    public static string FormatEphemeralNote(DateTime date, string? sender, string? receiver, string? text, IReadOnlyList<string> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        var what = string.IsNullOrEmpty(sender)
            ? "скрытое служебное сообщение бота"
            : $"скрытое сообщение от {sender}";
        var whom = string.IsNullOrEmpty(receiver)
            ? "его видел только один участник"
            : $"его видел только {receiver}";
        var excerpt = Excerpt(text);
        if (excerpt.Length is 0)
        {
            excerpt = "без текста";
        }

        var note = $"[{FormatTimestamp(date)} | {what}, {whom}, остальные участники - нет: «{excerpt}»";
        return attachments.Count switch
        {
            0 => $"{note}]",
            1 => $"{note}; к нему приложено вложение - {attachments[0]}]",
            _ => $"{note}; к нему приложены вложения - {string.Join("; ", attachments)}]"
        };
    }

    /// <summary>
    ///     Пометка в конце user-блока о вложениях, которые ушли в чат вместе со следующей за ним
    ///     твоей репликой (например, картинка-ответ на команду). Стоит в user-блоке, а не в самой
    ///     реплике: всё, что модель видит в своих репликах, она норовит воспроизвести.
    /// </summary>
    /// <param name="attachments">Вложения одной фразой каждое (см. <see cref="DescribeHistoryMedia" />).</param>
    public static string FormatBotAttachmentsNote(IReadOnlyList<string> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentOutOfRangeException.ThrowIfZero(attachments.Count);
        return attachments.Count == 1
            ? $"{BotAttachmentsNotePrefix}вложение - {attachments[0]}]"
            : $"{BotAttachmentsNotePrefix}вложения - {string.Join("; ", attachments)}]";
    }

    /// <summary>
    ///     Служебная строка с текущими датой и временем. Стоит в самом конце запроса, после
    ///     истории и нового сообщения: так системный промпт и история не меняются от запроса
    ///     к запросу, и сервер модели переиспользует их из prefix cache.
    /// </summary>
    public static string FormatCurrentTimeNote(DateTimeOffset now)
    {
        return $"{CurrentTimeNotePrefix}{FormatTimestamp(now)}]";
    }

    /// <summary>
    ///     Текст, который модель видит вместо вложения текущего сообщения или реплая, когда само
    ///     вложение к запросу не приложено.
    /// </summary>
    /// <param name="media">Вложение.</param>
    /// <param name="modelSupportsKind">Капабилити модели покрывают вложения такого вида.</param>
    /// <remarks>
    ///     Готовое описание всегда важнее общих слов: у аудио, голосовых и файлов в нём лежат
    ///     метаданные (имя, тип, длительность, размер), у опроса или геопозиции - всё их содержимое.
    ///     Фраза про неподдерживаемое распознавание - только когда описания нет вовсе: иначе модель
    ///     теряла бы даже то, что о вложении известно.
    /// </remarks>
    public static string DescribeAttachment(DbChatMessageMedia media, bool modelSupportsKind)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (!string.IsNullOrWhiteSpace(media.ShortDescription))
        {
            return media.ShortDescription;
        }

        return modelSupportsKind
            ? DescribeMedia(media)
            : LlmCapabilitiesConfiguration.DescribeUnsupported(media.Kind, media.IsAnimated);
    }

    /// <summary>
    ///     Текст вместо вложения, которое сервер модели отказался принять (например, видео,
    ///     которое он не смог декодировать): запрос повторяется без него.
    /// </summary>
    public static string DescribeRejectedMedia(DbChatMessageMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return !string.IsNullOrWhiteSpace(media.ShortDescription)
            ? media.ShortDescription
            : "Разглядеть не удалось: сервер модели не смог открыть это вложение.";
    }

    /// <summary>
    ///     Строка вложения с его текстовым описанием: "[картинка 2 из 3: что на ней]".
    /// </summary>
    public static string FormatMediaLine(DbChatMessageMedia media, int index, int count, string description)
    {
        ArgumentNullException.ThrowIfNull(media);
        return $"[{DescribeMediaInline(media, index, count, description)}]";
    }

    /// <summary>
    ///     Строка вложения сообщения из истории: ссылка на медиа-часть, если в этом запросе вложение
    ///     приложено нативно, иначе его описание (см. <see cref="DescribeHistoryMedia" />).
    /// </summary>
    public static string FormatHistoryMediaLine(DbChatMessageMedia media, int index, int count, EmbeddedMediaReference? reference)
    {
        return $"[{DescribeHistoryMedia(media, index, count, reference)}]";
    }

    /// <summary>
    ///     Вложение сообщения из истории одной фразой, без скобок, - для строки вложения и для
    ///     служебных пометок, внутри которых оно упоминается: "картинка: что на ней" или, если в
    ///     этом запросе вложение приложено нативно, "картинка - это медиа-часть 1 этого запроса, смотри её сам".
    /// </summary>
    /// <param name="media">Вложение.</param>
    /// <param name="index">Номер вложения в сообщении.</param>
    /// <param name="count">Сколько всего вложений в сообщении.</param>
    /// <param name="reference">Медиа-часть запроса, если вложение приложено к нему нативно.</param>
    public static string DescribeHistoryMedia(DbChatMessageMedia media, int index, int count, EmbeddedMediaReference? reference)
    {
        ArgumentNullException.ThrowIfNull(media);
        return reference is null
            ? DescribeMediaInline(media, index, count, DescribeMedia(media))
            : DescribeEmbeddedMediaInline(media, index, count, reference.PartNumber, reference.IsStaticPreview);
    }

    /// <summary>
    ///     Строка вложения, которое приложено к запросу само по себе: модель смотрит медиа-часть,
    ///     а строка говорит, какая из медиа-частей к какому сообщению относится.
    /// </summary>
    /// <param name="media">Вложение.</param>
    /// <param name="index">Номер вложения в сообщении.</param>
    /// <param name="count">Сколько всего вложений в сообщении.</param>
    /// <param name="partNumber">Номер медиа-части запроса.</param>
    /// <param name="isStaticPreview">
    ///     Вместо движущегося вложения приложено только его статическое превью: по одному кадру
    ///     о движении не судят, и модель должна это знать.
    /// </param>
    /// <param name="renderingNote">
    ///     Оговорка о том, как вложение подготовлено к показу, - например, что прозрачный фон
    ///     отрисованного стикера заменён серым. Без неё модель описывает подложку как часть рисунка.
    /// </param>
    public static string FormatEmbeddedMediaLine(
        DbChatMessageMedia media,
        int index,
        int count,
        int partNumber,
        bool isStaticPreview,
        string? renderingNote = null)
    {
        ArgumentNullException.ThrowIfNull(media);
        var line = DescribeEmbeddedMediaInline(media, index, count, partNumber, isStaticPreview);
        return string.IsNullOrWhiteSpace(renderingNote)
            ? $"[{line}]"
            : $"[{line}. {CleanInline(renderingNote)}]";
    }

    /// <summary>
    ///     Короткая метка вложения для цитаты: "[картинка]", "[стикер 😀]".
    /// </summary>
    public static string FormatMediaMarker(DbChatMessageMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        var emoji = CleanInline(media.Emoji);
        var kind = MediaKindNames.Describe(media.Kind, media.IsAnimated);
        return emoji.Length is 0 ? $"[{kind}]" : $"[{kind} {emoji}]";
    }

    /// <summary>
    ///     Пометка в конце user-блока о том, что следующая за ним реплика бота писалась под
    ///     разовой дополнительной просьбой. Стоит в user-блоке, а не в самой реплике: всё, что
    ///     модель видит в своих репликах, она норовит воспроизвести.
    /// </summary>
    public static string FormatCustomPromptNote(DbCustomPromptScope scope, string? author)
    {
        return scope switch
        {
            DbCustomPromptScope.Personal =>
                $"[Следующий ответ ты писал под разовой просьбой пользователя {author}; её стиль действует только на тот ответ]",
            DbCustomPromptScope.Chat =>
                "[Следующий ответ ты писал под разовой просьбой, заданной на весь чат; её стиль действует только на тот ответ]",
            _ => string.Empty
        };
    }

    /// <summary>
    ///     Дополнительная просьба, под которой пишется этот ответ, - блоком между двумя пометками.
    /// </summary>
    /// <remarks>
    ///     Стоит после истории, прямо перед новым сообщением, а не в системном промпте: персональная
    ///     просьба у каждого участника своя, и перед историей она меняла бы начало запроса при каждой
    ///     смене автора - сервер модели считал бы всю историю заново.
    /// </remarks>
    /// <param name="customPrompt">Просьба, которая действует на этот ответ.</param>
    /// <param name="author">Подпись участника, которому бот отвечает, - для персональной просьбы.</param>
    public static string FormatAppliedCustomPrompt(AppliedCustomPrompt customPrompt, string? author)
    {
        ArgumentNullException.ThrowIfNull(customPrompt);
        var isPersonal = customPrompt.Scope is DbCustomPromptScope.Personal;
        var start = isPersonal
            ? $"{AppliedCustomPromptStartPrefix}{author}, которому ты сейчас отвечаешь, попросил тебя о следующем:]"
            : $"{AppliedCustomPromptStartPrefix}Для всего чата задано следующее:]";
        var others = isPersonal
            ? "написанных под другими просьбами (перед ними стоит пометка в квадратных скобках) или вовсе без просьбы"
            : "написанных под персональными просьбами отдельных участников (перед ними стоит пометка в квадратных скобках)";
        return string.Join(
            Environment.NewLine,
            start,
            customPrompt.Prompt,
            $"{AppliedCustomPromptEndPrefix}Ты обязан следовать ей при формировании ответа. Действует только она: стиль своих прошлых ответов из истории, {others}, не перенимай]");
    }

    /// <summary>
    ///     Та же пометка, что у <see cref="FormatCustomPromptNote" />, но внутри строки реплая на сообщение бота.
    /// </summary>
    public static string FormatReplyCustomPromptNote(DbCustomPromptScope scope, string? author)
    {
        return scope switch
        {
            DbCustomPromptScope.Personal =>
                $"ты писал его под разовой просьбой пользователя {author}; её стиль на текущий ответ не переносится",
            DbCustomPromptScope.Chat =>
                "ты писал его под разовой просьбой, заданной на весь чат; её стиль на текущий ответ не переносится",
            _ => string.Empty
        };
    }

    /// <summary>
    ///     Начало сообщения для цитаты в строке реплая: одна строка, не длиннее
    ///     <see cref="ExcerptMaxLength" /> символов, обрезанная по границе слова.
    /// </summary>
    public static string Excerpt(string? text)
    {
        return Truncate(CleanInline(text), ExcerptMaxLength);
    }

    /// <summary>
    ///     Процитированный фрагмент для строки реплая текущего сообщения: одной строкой, но
    ///     целиком, а не первые <see cref="ExcerptMaxLength" /> символов, - вопрос задают
    ///     именно о нём. В строках реплаев истории цитата сокращается, как и всё остальное,
    ///     через <see cref="Excerpt" />.
    /// </summary>
    public static string Quote(string? text)
    {
        return Truncate(CleanInline(text), QuoteMaxLength);
    }

    /// <summary>
    ///     Текст, который модель видит вместо вложения: компактное описание, а если его ещё нет -
    ///     объяснение по состоянию обработки.
    /// </summary>
    public static string DescribeMedia(DbChatMessageMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (!string.IsNullOrWhiteSpace(media.ShortDescription))
        {
            return media.ShortDescription;
        }

        return media.Status switch
        {
            DbMediaRecognitionStatus.Pending => "Описание ещё готовится, разглядеть не успели.",
            DbMediaRecognitionStatus.Unsupported => "Разглядеть нечего: показать модели этот файл не получилось.",
            _ => "Разглядеть не удалось."
        };
    }

    /// <summary>
    ///     Убирает из начала ответа модели служебную разметку, если та всё же её воспроизвела:
    ///     заголовок сообщения, строку реплая, разделитель, строку с текущим временем, пометку
    ///     о вложениях своей реплики или отметку о вызовах инструментов. В чат это уходить не должно.
    /// </summary>
    public static string StripLeakedMarkup(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var remaining = text.AsSpan().TrimStart();
        while (!remaining.IsEmpty)
        {
            // Отметка бывает и на одной строке с ответом, поэтому она вычищается не построчно
            var withoutMark = ToolCallsMark.Strip(remaining);
            if (withoutMark.Length < remaining.Length)
            {
                remaining = withoutMark.TrimStart();
                continue;
            }

            var lineEnd = remaining.IndexOf('\n');
            var line = (lineEnd < 0 ? remaining : remaining[..lineEnd]).TrimEnd();
            if (!IsLeakedMarkupLine(line))
            {
                break;
            }

            remaining = lineEnd < 0 ? ReadOnlySpan<char>.Empty : remaining[(lineEnd + 1)..].TrimStart();
        }

        return remaining.Length == text.Length ? text : remaining.ToString();
    }

    private static bool IsLeakedMarkupLine(ReadOnlySpan<char> line)
    {
        return line.SequenceEqual(CurrentMessageMarker)
               || line.StartsWith("↳ в ответ на ", StringComparison.Ordinal)
               || line.StartsWith(CurrentTimeNotePrefix, StringComparison.Ordinal)
               || line.StartsWith(BotAttachmentsNotePrefix, StringComparison.Ordinal)
               || HeaderLineRegex().IsMatch(line);
    }

    [GeneratedRegex(@"^#\d+(, #\d+)* \| \d{4}-\d{2}-\d{2} \d{2}:\d{2} \| ")]
    private static partial Regex HeaderLineRegex();

    /// <summary>
    ///     "картинка 2 из 3: что на ней".
    /// </summary>
    private static string DescribeMediaInline(DbChatMessageMedia media, int index, int count, string description)
    {
        return $"{FormatMediaLabel(media, index, count)}: {CleanInline(description)}";
    }

    /// <summary>
    ///     "картинка - это медиа-часть 1 этого запроса, смотри её сам".
    /// </summary>
    private static string DescribeEmbeddedMediaInline(DbChatMessageMedia media, int index, int count, int partNumber, bool isStaticPreview)
    {
        var label = FormatMediaLabel(media, index, count);
        var part = partNumber.ToString(CultureInfo.InvariantCulture);
        return isStaticPreview
            ? $"{label} - медиа-часть {part} этого запроса: только один статический кадр-превью, само движение показать не получилось"
            : $"{label} - это медиа-часть {part} этого запроса, смотри её сам";
    }

    /// <summary>
    ///     "картинка", "картинка 2 из 3", "стикер 😀 из набора «Cats»".
    /// </summary>
    private static string FormatMediaLabel(DbChatMessageMedia media, int index, int count)
    {
        var builder = new StringBuilder(MediaKindNames.Describe(media.Kind, media.IsAnimated));
        if (count > 1)
        {
            builder
                .Append(' ')
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append(" из ")
                .Append(count.ToString(CultureInfo.InvariantCulture));
        }

        var emoji = CleanInline(media.Emoji);
        if (emoji.Length > 0)
        {
            builder.Append(' ').Append(emoji);
        }

        var setName = CleanInline(media.SetName);
        if (setName.Length > 0)
        {
            builder.Append(" из набора «").Append(setName).Append('»');
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Пометка в строке реплая о том, что в кавычках цитата - выделенный автором фрагмент,
    ///     а не начало сообщения.
    /// </summary>
    private static string QuoteMark(bool isQuote)
    {
        return isQuote ? ", цитата из него" : string.Empty;
    }

    /// <summary>
    ///     Обрезает строку до <paramref name="maxLength" /> символов по границе слова.
    /// </summary>
    private static string Truncate(string line, int maxLength)
    {
        if (line.Length <= maxLength)
        {
            return line;
        }

        var cut = line.LastIndexOf(' ', maxLength, StringComparison.Ordinal);
        if (cut < maxLength / 2)
        {
            cut = maxLength;
        }

        // Не резать суррогатную пару пополам: половинка эмодзи - невалидный UTF-16
        if (char.IsHighSurrogate(line[cut - 1]))
        {
            cut--;
        }

        return string.Concat(line.AsSpan(0, cut).TrimEnd(), "…");
    }

    /// <summary>
    ///     Одна строка без переводов строк, лишних пробелов и символа «|», которым разделены
    ///     поля заголовка.
    /// </summary>
    private static string CleanInline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch is '|' ? '/' : ch);
        }

        return builder.ToString();
    }
}

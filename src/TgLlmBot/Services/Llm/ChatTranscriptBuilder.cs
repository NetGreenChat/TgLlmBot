using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Extensions.AI;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Собирает историю чата в реплики для модели: сообщения участников - блоками с ролью
///     user, собственные ответы бота - репликами с ролью assistant.
/// </summary>
/// <remarks>
///     <para>
///         Роли - самый сильный сигнал, по которому модель обучена отличать "что говорил я" от
///         "что говорили мне". Пока вся история ехала JSON-ом в роли user, модель с небольшим
///         числом параметров путала свои ответы с чужими сообщениями, а авторов - между собой.
///         Поэтому ответы бота уходят его собственными прошлыми репликами, а сообщения участников -
///         текстом с заголовком, где автор назван словами (см. <see cref="ChatTranscriptFormat" />).
///     </para>
///     <para>
///         Реплики строго чередуются: user, assistant, user, ... - и заканчиваются user-репликой
///         с сообщением, на которое надо ответить. Подряд идущие сообщения участников склеиваются
///         в один блок, подряд идущие ответы бота - в одну реплику: так шаблон любой модели
///         получает ту структуру диалога, на которой её учили. Исключение - ответы под разными
///         разовыми просьбами: каждый из них получает свою реплику и свою пометку перед ней.
///     </para>
///     <para>
///         Эфемерные сообщения (их видел только один участник) репликой бота не становятся: в
///         истории они остаются служебной строкой в user-блоке, с пометкой, кому были показаны.
///     </para>
///     <para>
///         Бот видит и то, что сам отправил в чат: вложения его сообщений (например, картинка-ответ
///         на команду) описаны пометкой в конце user-блока перед его репликой, а у эфемерного
///         сообщения - в той же служебной строке. В саму реплику они не попадают, а отметка о вызовах
///         инструментов (см. <see cref="ToolCallsMark" />) из неё убирается: что модель видит
///         в своих репликах, то она и пишет дальше.
///     </para>
///     <para>
///         Вложения сообщения, на которое отвечают, уезжают в запрос нативно - медиа-частями, - а
///         само сообщение при этом часто ещё лежит в окне истории. Пока такое вложение не описано,
///         в истории у него стоит ссылка на медиа-часть, а не состояние описания
///         (см. <see cref="EmbeddedMediaReference" />).
///     </para>
///     <para>
///         Порядок частей запроса - от того, что не меняется, к тому, что в каждом запросе своё.
///         История от запроса к запросу только дописывается в конец, и сервер модели берёт её уже
///         посчитанной (prefix cache). Поэтому всё, что относится только к этому ответу, стоит после
///         неё: ранние сообщения ветки, дополнительная просьба, вложения, само сообщение и текущее
///         время. Окажись что-то из этого перед историей или внутри неё - после него пришлось бы
///         считать заново всё.
///     </para>
/// </remarks>
public static class ChatTranscriptBuilder
{
    private static readonly string BlockSeparator = Environment.NewLine + Environment.NewLine;

    /// <summary>
    ///     Реплики запроса на ответ, без системного промпта. Последняя - user-реплика с хвостом
    ///     истории после последнего ответа бота, всем, что относится только к этому ответу, самим
    ///     сообщением, на которое бот отвечает, и служебной строкой с текущим временем в самом конце.
    /// </summary>
    public static ChatMessage[] BuildConversation(ChatConversationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var history = request.ContextMessages
            .Where(x => !request.ExcludedMessageIds.Contains(x.MessageId))
            .ToArray();
        var historyIds = history
            .Where(static x => !x.IsEphemeral)
            .Select(static x => x.MessageId)
            .ToHashSet();
        // Ранние сообщения ветки реплаев: только те, что в окно истории не попали
        var threadMessages = request.ThreadMessages
            .Where(x => !x.IsEphemeral && !historyIds.Contains(x.MessageId) && !request.ExcludedMessageIds.Contains(x.MessageId))
            .ToArray();
        var entries = TranscriptEntry.Group(history);
        var thread = TranscriptEntry.Group(threadMessages);
        var quoted = TranscriptEntry.Group(request.QuotedMessages);
        var lookup = new EntryLookup(thread.Concat(entries).Concat(quoted));
        var embedded = new EmbeddedMediaLookup(request.EmbeddedMedia);

        var turns = new TurnSequence(request.Authors, lookup, embedded);
        foreach (var entry in entries)
        {
            turns.Add(entry);
        }

        // Дальше - только то, что относится к этому ответу: следующий запрос до этого места
        // начнётся точно так же
        if (thread.Count > 0)
        {
            turns.AddNote(ChatTranscriptFormat.ThreadStartNote);
            foreach (var entry in thread)
            {
                turns.Add(entry);
            }

            turns.AddNote(ChatTranscriptFormat.ThreadEndNote);
        }

        if (request.CustomPrompt.IsApplied)
        {
            turns.AddNote(ChatTranscriptFormat.FormatAppliedCustomPrompt(request.CustomPrompt, request.Authors.Resolve(request.CustomPrompt.UserId)));
        }

        return turns.Complete(request.CurrentMessageBlock, request.CurrentMessageMedia, request.CurrentTime);
    }

    /// <summary>
    ///     История одним текстом - для описателя вложений, которому она нужна только как
    ///     подсказка, какие детали вложения важно сохранить. Ролей в таком тексте нет, поэтому
    ///     сообщения бота подписаны его именем наравне с участниками.
    /// </summary>
    public static string BuildTranscript(DbChatMessage[] contextMessages, string botName)
    {
        ArgumentNullException.ThrowIfNull(contextMessages);
        return BuildTranscript(contextMessages, botName, ChatAuthorDirectory.FromMessages(contextMessages));
    }

    /// <summary>
    ///     То же, но с готовым справочником подписей - когда подписи участников нужны вызывающему
    ///     коду ещё где-то в промпте и должны совпадать с заголовками буква в букву.
    /// </summary>
    public static string BuildTranscript(DbChatMessage[] contextMessages, string botName, ChatAuthorDirectory authors)
    {
        ArgumentNullException.ThrowIfNull(contextMessages);
        ArgumentException.ThrowIfNullOrWhiteSpace(botName);
        ArgumentNullException.ThrowIfNull(authors);
        var entries = TranscriptEntry.Group(contextMessages);
        if (entries.Count is 0)
        {
            return string.Empty;
        }

        var lookup = new EntryLookup(entries);
        var botParticipant = ChatTranscriptFormat.FormatBotParticipant(botName);
        var blocks = entries.Select(entry => entry.IsEphemeral
            ? RenderEphemeralEntry(entry, authors, botParticipant, EmbeddedMediaLookup.Empty)
            : RenderUserEntry(entry, lookup, authors, botParticipant, EmbeddedMediaLookup.Empty));
        return string.Join(BlockSeparator, blocks);
    }

    /// <summary>
    ///     Сообщение в виде текста: заголовок, строка реплая, строки вложений, текст.
    /// </summary>
    /// <param name="entry">Логическое сообщение: одно сообщение чата или альбом.</param>
    /// <param name="lookup">Поиск сообщений истории по id - для строки реплая.</param>
    /// <param name="authors">Подписи участников чата.</param>
    /// <param name="botParticipant">
    ///     Подпись бота для текста без ролей. Если <see langword="null" />, сообщения бота
    ///     в такой текст не попадают (они уходят assistant-репликами), а реплай на них
    ///     пишется как "в ответ на твоё сообщение".
    /// </param>
    /// <param name="embedded">Вложения истории, приложенные к запросу нативно.</param>
    private static string RenderUserEntry(
        TranscriptEntry entry,
        EntryLookup lookup,
        ChatAuthorDirectory authors,
        string? botParticipant,
        EmbeddedMediaLookup embedded)
    {
        var author = entry.IsBot && botParticipant is not null ? botParticipant : authors.Describe(entry.Head);
        var attachments = entry.Attachments;
        var builder = new StringBuilder();
        builder.Append(ChatTranscriptFormat.FormatHeader(entry.MessageIds, entry.Date, author, attachments.Length));
        var replyLine = RenderReplyLine(entry.Head, lookup, authors, botParticipant);
        if (replyLine is not null)
        {
            builder.AppendLine().Append(replyLine);
        }

        for (var i = 0; i < attachments.Length; i++)
        {
            var attachment = attachments[i];
            builder.AppendLine().Append(ChatTranscriptFormat.FormatHistoryMediaLine(attachment.Media, i + 1, attachments.Length, embedded.Find(attachment)));
        }

        var text = entry.Text;
        if (text.Length > 0)
        {
            builder.AppendLine().Append(text);
        }
        else if (attachments.Length is 0)
        {
            builder.AppendLine().Append("[пустое сообщение]");
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Эфемерное сообщение - служебной строкой: без заголовка с id (у таких сообщений он
    ///     всегда 0), с пометкой, кому оно было показано, и с его вложениями.
    /// </summary>
    /// <param name="entry">Эфемерное сообщение.</param>
    /// <param name="authors">Подписи участников чата.</param>
    /// <param name="botParticipant">
    ///     Подпись бота для текста без ролей. Если <see langword="null" />, служебное сообщение
    ///     бота подписывается просто как сообщение бота - в запросе на ответ бот это "ты".
    /// </param>
    /// <param name="embedded">Вложения истории, приложенные к запросу нативно.</param>
    private static string RenderEphemeralEntry(TranscriptEntry entry, ChatAuthorDirectory authors, string? botParticipant, EmbeddedMediaLookup embedded)
    {
        var head = entry.Head;
        var sender = entry.IsBot ? botParticipant : authors.Describe(head);
        var receiver = authors.Resolve(head.EphemeralReceiverUserId);
        return ChatTranscriptFormat.FormatEphemeralNote(head.Date, sender, receiver, entry.Text, DescribeAttachments(entry, embedded));
    }

    /// <summary>
    ///     Вложения сообщения одной фразой каждое - для служебных строк и пометок, где они
    ///     упоминаются внутри другой строки.
    /// </summary>
    private static string[] DescribeAttachments(TranscriptEntry entry, EmbeddedMediaLookup embedded)
    {
        var attachments = entry.Attachments;
        var result = new string[attachments.Length];
        for (var i = 0; i < attachments.Length; i++)
        {
            var attachment = attachments[i];
            result[i] = ChatTranscriptFormat.DescribeHistoryMedia(attachment.Media, i + 1, attachments.Length, embedded.Find(attachment));
        }

        return result;
    }

    /// <summary>
    ///     Строка реплая сообщения истории или <see langword="null" />, если сообщение - не реплай.
    /// </summary>
    /// <remarks>
    ///     Если автор ответил на выделенный фрагмент, в кавычках стоит этот фрагмент вместо начала
    ///     сообщения - в истории тоже сокращённый, как и любая цитата в строке реплая.
    /// </remarks>
    private static string? RenderReplyLine(DbChatMessage message, EntryLookup lookup, ChatAuthorDirectory authors, string? botParticipant)
    {
        var quote = ChatTranscriptFormat.Excerpt(message.ReplyToQuoteText);
        var isQuote = quote.Length > 0;
        if (message.ReplyToMessageId is not { } targetMessageId)
        {
            // Реплай на сообщение из другого чата приходит без него самого, только с цитатой
            return isQuote ? ChatTranscriptFormat.FormatExternalReplyLine(quote) : null;
        }

        if (targetMessageId == 0)
        {
            // Реплай на эфемерное сообщение: id у всех таких сообщений 0, сослаться на него нечем
            return null;
        }

        var target = lookup.Find(targetMessageId);
        if (target is null)
        {
            return ChatTranscriptFormat.FormatUnavailableReplyLine(targetMessageId, quote);
        }

        var excerpt = isQuote ? quote : ChatTranscriptFormat.Excerpt(target.QuoteText);
        if (!target.IsBot)
        {
            return ChatTranscriptFormat.FormatReplyLine(targetMessageId, authors.Describe(target.Head), excerpt, isQuote);
        }

        if (botParticipant is not null)
        {
            return ChatTranscriptFormat.FormatReplyLine(targetMessageId, botParticipant, excerpt, isQuote);
        }

        var note = target.CustomPromptScope is DbCustomPromptScope.None
            ? null
            : ChatTranscriptFormat.FormatReplyCustomPromptNote(target.CustomPromptScope, authors.Resolve(target.CustomPromptUserId));
        return ChatTranscriptFormat.FormatBotReplyLine(targetMessageId, excerpt, note, isQuote);
    }

    /// <summary>
    ///     Ответ бота - только его текст, без заголовка и прочей разметки: что модель видит
    ///     в своих репликах, то она и пишет дальше.
    /// </summary>
    private static string RenderBotEntry(TranscriptEntry entry)
    {
        var text = entry.Text;
        return text.Length > 0 ? text : "[вложение без текста]";
    }

    /// <summary>
    ///     Чередующиеся реплики запроса: копит сообщения участников в user-блок, ответы бота -
    ///     в assistant-реплику и закрывает пары по мере того, как они сменяют друг друга.
    /// </summary>
    private sealed class TurnSequence
    {
        private readonly ChatAuthorDirectory _authors;
        private readonly List<TranscriptEntry> _botBlock = new();
        private readonly EmbeddedMediaLookup _embedded;
        private readonly EntryLookup _lookup;
        private readonly List<ChatMessage> _turns = new();
        private readonly List<string> _userBlock = new();

        public TurnSequence(ChatAuthorDirectory authors, EntryLookup lookup, EmbeddedMediaLookup embedded)
        {
            _authors = authors;
            _lookup = lookup;
            _embedded = embedded;
        }

        public void Add(TranscriptEntry entry)
        {
            if (entry.IsEphemeral)
            {
                AddNote(RenderEphemeralEntry(entry, _authors, null, _embedded));
                return;
            }

            if (entry.IsBot)
            {
                _botBlock.Add(entry);
                return;
            }

            FlushBotBlock();
            _userBlock.Add(RenderUserEntry(entry, _lookup, _authors, null, _embedded));
        }

        /// <summary>
        ///     Служебная строка в текущий user-блок - после всех уже накопленных ответов бота.
        /// </summary>
        public void AddNote(string note)
        {
            FlushBotBlock();
            _userBlock.Add(note);
        }

        /// <summary>
        ///     Последняя user-реплика: хвост истории после последнего ответа бота и само сообщение,
        ///     отделённое разделителем, - иначе модель отвечала бы на весь блок разом. Вложения стоят
        ///     прямо перед сообщением, после хвоста истории: он такой же и в следующем запросе. Текущее
        ///     время - в самом конце, после всего остального.
        /// </summary>
        public ChatMessage[] Complete(string currentMessageBlock, IReadOnlyList<AIContent> currentMessageMedia, DateTimeOffset? currentTime)
        {
            FlushBotBlock();
            var contents = new List<AIContent>(currentMessageMedia.Count + 2);
            if (currentMessageMedia.Count > 0 && _userBlock.Count > 0)
            {
                contents.Add(new TextContent(string.Join(BlockSeparator, _userBlock) + BlockSeparator));
                _userBlock.Clear();
            }

            contents.AddRange(currentMessageMedia);
            _userBlock.Add(string.Concat(ChatTranscriptFormat.CurrentMessageMarker, Environment.NewLine, currentMessageBlock));
            if (currentTime is { } now)
            {
                _userBlock.Add(ChatTranscriptFormat.FormatCurrentTimeNote(now));
            }

            contents.Add(new TextContent(string.Join(BlockSeparator, _userBlock)));
            _turns.Add(new ChatMessage(ChatRole.User, contents));
            _userBlock.Clear();
            return _turns.ToArray();
        }

        /// <summary>
        ///     Закрывает пары реплик: накопленный блок сообщений участников и следующие за ним
        ///     ответы бота. Ответы под разными разовыми просьбами получают по своей реплике, и
        ///     перед каждой - пометка, под какой просьбой она писалась: пометка встаёт в конец
        ///     user-блока, прямо перед репликой, к которой относится. Так же, пометкой перед
        ///     репликой, описаны вложения, которые бот отправил вместе с ней.
        /// </summary>
        private void FlushBotBlock()
        {
            if (_botBlock.Count is 0)
            {
                return;
            }

            var groups = SplitByCustomPrompt(_botBlock);
            for (var i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                if (_turns.Count is 0 && _userBlock.Count is 0)
                {
                    // Реплики обязаны чередоваться: user-реплика нужна даже перед самым первым ответом
                    _userBlock.Add(ChatTranscriptFormat.HistoryStartNote);
                }

                var head = group[0];
                if (head.CustomPromptScope is not DbCustomPromptScope.None)
                {
                    _userBlock.Add(ChatTranscriptFormat.FormatCustomPromptNote(head.CustomPromptScope, _authors.Resolve(head.CustomPromptUserId)));
                }
                else if (i > 0)
                {
                    // Ответ без просьбы сразу за ответом под просьбой: без пометки user-реплика между
                    // ними была бы пустой, а граница стиля - неочевидной
                    _userBlock.Add(ChatTranscriptFormat.NoCustomPromptNote);
                }

                var attachments = group.SelectMany(entry => DescribeAttachments(entry, _embedded)).ToArray();
                if (attachments.Length > 0)
                {
                    _userBlock.Add(ChatTranscriptFormat.FormatBotAttachmentsNote(attachments));
                }

                _turns.Add(new ChatMessage(ChatRole.User, string.Join(BlockSeparator, _userBlock)));
                _turns.Add(new ChatMessage(ChatRole.Assistant, string.Join(BlockSeparator, group.Select(RenderBotEntry))));
                _userBlock.Clear();
            }

            _botBlock.Clear();
        }

        /// <summary>
        ///     Делит подряд идущие ответы бота на группы с одной и той же разовой просьбой: части
        ///     одного длинного ответа остаются вместе, а ответы двум участникам под разными
        ///     просьбами - нет.
        /// </summary>
        private static List<List<TranscriptEntry>> SplitByCustomPrompt(List<TranscriptEntry> botBlock)
        {
            var groups = new List<List<TranscriptEntry>>();
            foreach (var entry in botBlock)
            {
                var last = groups.Count > 0 ? groups[^1] : null;
                if (last is not null
                    && last[0].CustomPromptScope == entry.CustomPromptScope
                    && last[0].CustomPromptUserId == entry.CustomPromptUserId)
                {
                    last.Add(entry);
                    continue;
                }

                groups.Add([entry]);
            }

            return groups;
        }
    }

    /// <summary>
    ///     Логическое сообщение: одно сообщение чата или альбом, собранный из частей.
    /// </summary>
    private sealed class TranscriptEntry
    {
        private readonly List<DbChatMessage> _parts = new(1);

        private TranscriptEntry(DbChatMessage head)
        {
            _parts.Add(head);
        }

        public DbChatMessage Head => _parts[0];

        public bool IsBot => Head.IsLlmReplyToMessage;

        /// <summary>
        ///     Сообщение видел только один участник чата.
        /// </summary>
        public bool IsEphemeral => Head.IsEphemeral;

        public DateTime Date => Head.Date;

        public int[] MessageIds => _parts.Select(static x => x.MessageId).ToArray();

        public DbChatMessageMedia[] Media => _parts.SelectMany(static x => x.Media.OrderBy(static m => m.Order)).ToArray();

        /// <summary>
        ///     Вложения всех частей в порядке отправки - вместе с id сообщения, в котором каждое пришло.
        /// </summary>
        public EntryAttachment[] Attachments => _parts
            .SelectMany(static part => part.Media
                .OrderBy(static m => m.Order)
                .Select(media => new EntryAttachment(part.MessageId, media)))
            .ToArray();

        /// <summary>
        ///     Текст сообщения. У ответа бота - только то, что написала модель, без отметки о вызовах
        ///     инструментов (см. <see cref="ToolCallsMark" />).
        /// </summary>
        public string Text => IsBot ? ToolCallsMark.Strip(OriginalText).ToString() : OriginalText;

        public DbCustomPromptScope CustomPromptScope => ScopedPart?.CustomPromptScope ?? DbCustomPromptScope.None;

        public long? CustomPromptUserId => ScopedPart?.CustomPromptUserId;

        /// <summary>
        ///     Чем сообщение цитируется в строке реплая: метки вложений и текст - такой, каким его
        ///     видят участники.
        /// </summary>
        public string QuoteText
        {
            get
            {
                var markers = Media.Select(ChatTranscriptFormat.FormatMediaMarker);
                return string.Join(' ', markers.Append(OriginalText).Where(static x => x.Length > 0));
            }
        }

        /// <summary>
        ///     Текст сообщения, как он стоит в чате. У альбома подпись лежит на одной из частей -
        ///     берётся первая непустая.
        /// </summary>
        private string OriginalText => _parts
            .Select(static x => (x.Text ?? x.Caption)?.Trim())
            .FirstOrDefault(static x => !string.IsNullOrEmpty(x)) ?? string.Empty;

        private DbChatMessage? ScopedPart => _parts.FirstOrDefault(static x => x.CustomPromptScope is not DbCustomPromptScope.None);

        /// <summary>
        ///     Собирает сообщения в логические: части альбома - в одно, остальные - как есть.
        ///     Порядок хронологический; внутри одной секунды - по id сообщения.
        /// </summary>
        /// <remarks>
        ///     У эфемерного сообщения id всегда 0, поэтому внутри своей секунды оно встаёт сразу за
        ///     сообщением, на которое отвечает (обычно это запрос, из-за которого его и показали), а
        ///     если реплая нет - в конец секунды.
        /// </remarks>
        public static List<TranscriptEntry> Group(IEnumerable<DbChatMessage> messages)
        {
            var entries = new List<TranscriptEntry>();
            var albums = new Dictionary<string, TranscriptEntry>(StringComparer.Ordinal);
            var ordered = messages
                .OrderBy(static x => x.Date)
                .ThenBy(static x => x.IsEphemeral ? x.ReplyToMessageId ?? int.MaxValue : x.MessageId)
                .ThenBy(static x => x.IsEphemeral ? 1 : 0);
            foreach (var message in ordered)
            {
                // Альбомы шлют только участники: бот отвечает текстом
                if (message.IsLlmReplyToMessage || message.IsEphemeral || string.IsNullOrEmpty(message.MediaGroupId))
                {
                    entries.Add(new(message));
                    continue;
                }

                if (albums.TryGetValue(message.MediaGroupId, out var album))
                {
                    album._parts.Add(message);
                    continue;
                }

                var entry = new TranscriptEntry(message);
                albums.Add(message.MediaGroupId, entry);
                entries.Add(entry);
            }

            return entries;
        }
    }

    /// <summary>
    ///     Вложение логического сообщения и id того сообщения чата, в котором оно физически пришло.
    /// </summary>
    private readonly record struct EntryAttachment(int MessageId, DbChatMessageMedia Media);

    /// <summary>
    ///     Поиск вложений истории, приложенных к запросу нативно, - по сообщению и номеру вложения в нём.
    /// </summary>
    private sealed class EmbeddedMediaLookup
    {
        public static readonly EmbeddedMediaLookup Empty = new([]);

        private readonly Dictionary<(int MessageId, int MediaOrder), EmbeddedMediaReference> _references = new();

        public EmbeddedMediaLookup(IEnumerable<EmbeddedMediaReference> references)
        {
            foreach (var reference in references)
            {
                // У эфемерных сообщений id всегда 0 - сослаться на их вложения нечем
                if (reference.MessageId != 0)
                {
                    _references.TryAdd((reference.MessageId, reference.MediaOrder), reference);
                }
            }
        }

        public EmbeddedMediaReference? Find(EntryAttachment attachment)
        {
            return attachment.MessageId == 0
                ? null
                : _references.GetValueOrDefault((attachment.MessageId, attachment.Media.Order));
        }
    }

    /// <summary>
    ///     Поиск логического сообщения по id любой из его частей - для строк реплаев.
    /// </summary>
    private sealed class EntryLookup
    {
        private readonly Dictionary<int, TranscriptEntry> _byMessageId = new();

        public EntryLookup(IEnumerable<TranscriptEntry> entries)
        {
            foreach (var entry in entries)
            {
                // Эфемерные сообщения по id не различить (он у всех 0), и реплаем на них не отвечают
                if (entry.IsEphemeral)
                {
                    continue;
                }

                foreach (var messageId in entry.MessageIds)
                {
                    _byMessageId.TryAdd(messageId, entry);
                }
            }
        }

        public TranscriptEntry? Find(int messageId)
        {
            return _byMessageId.GetValueOrDefault(messageId);
        }
    }
}

/// <summary>
///     Всё, из чего собираются реплики запроса на ответ.
/// </summary>
public sealed class ChatConversationRequest
{
    public ChatConversationRequest(
        DbChatMessage[] contextMessages,
        IReadOnlyCollection<DbChatMessage> threadMessages,
        IReadOnlyCollection<DbChatMessage> quotedMessages,
        IReadOnlySet<int> excludedMessageIds,
        ChatAuthorDirectory authors,
        AppliedCustomPrompt customPrompt,
        string currentMessageBlock,
        IReadOnlyList<AIContent> currentMessageMedia,
        IReadOnlyCollection<EmbeddedMediaReference> embeddedMedia,
        DateTimeOffset? currentTime)
    {
        ArgumentNullException.ThrowIfNull(contextMessages);
        ArgumentNullException.ThrowIfNull(threadMessages);
        ArgumentNullException.ThrowIfNull(quotedMessages);
        ArgumentNullException.ThrowIfNull(excludedMessageIds);
        ArgumentNullException.ThrowIfNull(authors);
        ArgumentNullException.ThrowIfNull(customPrompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentMessageBlock);
        ArgumentNullException.ThrowIfNull(currentMessageMedia);
        ArgumentNullException.ThrowIfNull(embeddedMedia);
        ContextMessages = contextMessages;
        ThreadMessages = threadMessages;
        QuotedMessages = quotedMessages;
        ExcludedMessageIds = excludedMessageIds;
        Authors = authors;
        CustomPrompt = customPrompt;
        CurrentMessageBlock = currentMessageBlock;
        CurrentMessageMedia = currentMessageMedia;
        EmbeddedMedia = embeddedMedia;
        CurrentTime = currentTime;
    }

    /// <summary>
    ///     История чата до текущего сообщения.
    /// </summary>
    public DbChatMessage[] ContextMessages { get; }

    /// <summary>
    ///     Более ранние сообщения ветки реплаев, к которой относится текущее сообщение: длинная
    ///     ветка выходит за окно истории, и без её начала модель теряет нить разговора. Те, что
    ///     и так есть в истории, второй раз не показываются.
    /// </summary>
    public IReadOnlyCollection<DbChatMessage> ThreadMessages { get; }

    /// <summary>
    ///     Сообщения, на которые ссылаются реплаи из истории, но которые в саму историю не
    ///     попали: они нужны только ради цитаты в строке реплая.
    /// </summary>
    public IReadOnlyCollection<DbChatMessage> QuotedMessages { get; }

    /// <summary>
    ///     Сообщения истории, которые в неё попадать не должны: само текущее сообщение и
    ///     остальные части его альбома - их содержимое и так уезжает в запрос отдельно.
    /// </summary>
    public IReadOnlySet<int> ExcludedMessageIds { get; }

    /// <summary>
    ///     Подписи участников - одни и те же во всём запросе.
    /// </summary>
    public ChatAuthorDirectory Authors { get; }

    /// <summary>
    ///     Дополнительная просьба, под которой пишется этот ответ.
    /// </summary>
    public AppliedCustomPrompt CustomPrompt { get; }

    /// <summary>
    ///     Текущее сообщение, уже отформатированное как блок текста в том же формате, что и история.
    /// </summary>
    public string CurrentMessageBlock { get; }

    /// <summary>
    ///     Маркеры вложений, приложенных к запросу нативно: они встают в последнюю user-реплику
    ///     прямо перед текущим сообщением.
    /// </summary>
    public IReadOnlyList<AIContent> CurrentMessageMedia { get; }

    /// <summary>
    ///     Какие из вложений истории приложены к запросу нативно, но ещё не описаны: в строке такого
    ///     вложения в истории стоит ссылка на медиа-часть.
    /// </summary>
    public IReadOnlyCollection<EmbeddedMediaReference> EmbeddedMedia { get; }

    /// <summary>
    ///     Текущие дата и время: служебной строкой в самом конце запроса. Не в системном промпте -
    ///     иначе каждый запрос менял бы начало промпта и сбрасывал prefix cache сервера модели.
    /// </summary>
    public DateTimeOffset? CurrentTime { get; }
}

/// <summary>
///     Подписи участников чата по id пользователя. Одного и того же участника модель должна
///     видеть под одной и той же подписью во всём запросе, даже если он менял имя: иначе
///     модель с небольшим числом параметров считает его двумя разными людьми.
/// </summary>
public sealed class ChatAuthorDirectory
{
    private readonly Dictionary<long, string> _labels = new();

    private ChatAuthorDirectory()
    {
    }

    /// <summary>
    ///     Собирает подписи по сообщениям участников. Сообщения идут в хронологическом порядке,
    ///     поэтому у каждого участника остаётся самая свежая подпись.
    /// </summary>
    public static ChatAuthorDirectory FromMessages(IEnumerable<DbChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var directory = new ChatAuthorDirectory();
        foreach (var message in messages.OrderBy(static x => x.Date).ThenBy(static x => x.MessageId))
        {
            if (message.IsLlmReplyToMessage || message.FromUserId is null)
            {
                continue;
            }

            directory._labels[message.FromUserId.Value] = ChatTranscriptFormat.FormatAuthor(
                message.FromUserId,
                message.FromFirstName,
                message.FromLastName,
                message.FromUsername);
        }

        return directory;
    }

    /// <summary>
    ///     Запоминает подпись участника поверх собранной из истории - например, автора
    ///     текущего сообщения, чьё имя Telegram только что прислал.
    /// </summary>
    public void Register(long userId, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        _labels[userId] = label;
    }

    public bool TryGet(long userId, out string label)
    {
        return _labels.TryGetValue(userId, out label!);
    }

    /// <summary>
    ///     Подпись автора сообщения из истории.
    /// </summary>
    public string Describe(DbChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.FromUserId is { } userId && _labels.TryGetValue(userId, out var label))
        {
            return label;
        }

        return ChatTranscriptFormat.FormatAuthor(message.FromUserId, message.FromFirstName, message.FromLastName, message.FromUsername);
    }

    /// <summary>
    ///     Подпись участника по id - для пометок о разовых просьбах и о том, кому показали
    ///     эфемерное сообщение. Если участник в истории не встречался, остаётся только id.
    /// </summary>
    public string? Resolve(long? userId)
    {
        if (userId is null)
        {
            return null;
        }

        return _labels.TryGetValue(userId.Value, out var label)
            ? label
            : ChatTranscriptFormat.FormatAuthor(userId, null, null, null);
    }
}

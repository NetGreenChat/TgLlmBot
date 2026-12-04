using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace TgLlmBot.DataAccess.Models;

public class DbChatMessage
{
    public DbChatMessage()
    {
    }

    public DbChatMessage(
        int messageId,
        long chatId,
        int? messageThreadId,
        int? replyToMessageId,
        string? replyToQuoteText,
        DateTime date,
        long? fromUserId,
        string? fromUsername,
        string? fromFirstName,
        string? fromLastName,
        string? text,
        string? caption,
        bool isLlmReplyToMessage,
        string? mediaGroupId,
        DbCustomPromptScope customPromptScope,
        long? customPromptUserId)
    {
        MessageId = messageId;
        ChatId = chatId;
        MessageThreadId = messageThreadId;
        ReplyToMessageId = replyToMessageId;
        ReplyToQuoteText = replyToQuoteText;
        Date = date;
        FromUserId = fromUserId;
        FromUsername = fromUsername;
        FromFirstName = fromFirstName;
        FromLastName = fromLastName;
        Text = text;
        Caption = caption;
        IsLlmReplyToMessage = isLlmReplyToMessage;
        MediaGroupId = mediaGroupId;
        CustomPromptScope = customPromptScope;
        CustomPromptUserId = customPromptUserId;
    }

    public Guid Id { get; set; }

    /// <summary>
    ///     Идентификатор сообщения в чате. У эфемерных сообщений Telegram всегда отдаёт 0 -
    ///     их отличает <see cref="EphemeralMessageId" />.
    /// </summary>
    public int MessageId { get; set; }

    /// <summary>
    ///     Идентификатор эфемерного сообщения - видимого только одному участнику чата. Telegram может
    ///     переиспользовать его после того, как сообщение удалили или оно истекло, поэтому ключом
    ///     сообщения он не служит.
    /// </summary>
    public int? EphemeralMessageId { get; set; }

    /// <summary>
    ///     Участник, которому было показано эфемерное сообщение.
    /// </summary>
    public long? EphemeralReceiverUserId { get; set; }

    /// <summary>
    ///     Эфемерное сообщение: видно только <see cref="EphemeralReceiverUserId" />, остальные
    ///     участники чата его не видели.
    /// </summary>
    [NotMapped]
    public bool IsEphemeral => MessageId == 0;

    /// <summary>
    ///     Когда сообщение в последний раз правили. Пусто, если его не правили.
    /// </summary>
    public DateTime? EditDate { get; set; }
    public long ChatId { get; set; }
    public int? MessageThreadId { get; set; }
    public int? ReplyToMessageId { get; set; }

    /// <summary>
    ///     Дословный текст процитированной части сообщения <see cref="ReplyToMessageId" />.
    ///     Заполнен, только когда автор ответил не на всё сообщение, а на выделенный его фрагмент.
    /// </summary>
    public string? ReplyToQuoteText { get; set; }

    public DateTime Date { get; set; }
    public long? FromUserId { get; set; }
    public string? FromUsername { get; set; }
    public string? FromFirstName { get; set; }
    public string? FromLastName { get; set; }
    public string? Text { get; set; }
    public string? Caption { get; set; }
    public bool IsLlmReplyToMessage { get; set; }

    /// <summary>
    ///     Идентификатор альбома Telegram. Картинки, отправленные одной пачкой, приходят
    ///     отдельными сообщениями с общим значением этого поля - по нему они собираются обратно.
    /// </summary>
    public string? MediaGroupId { get; set; }

    /// <summary>
    ///     Под какой дополнительной просьбой к системному промпту был сгенерирован этот ответ бота.
    ///     У сообщений пользователей и у служебных ответов команд всегда
    ///     <see cref="DbCustomPromptScope.None" />.
    /// </summary>
    /// <remarks>
    ///     Пометка уезжает в историю чата вместе с сообщением: по ней модель отличает свои ответы,
    ///     написанные под чужой разовой просьбой о стиле, от ответов в собственном обычном стиле -
    ///     и не тащит чужую стилистику в ответы остальным участникам чата.
    /// </remarks>
    public DbCustomPromptScope CustomPromptScope { get; set; }

    /// <summary>
    ///     Автор персональной просьбы, под которой сгенерирован ответ. Заполнен только при
    ///     <see cref="DbCustomPromptScope.Personal" />.
    /// </summary>
    public long? CustomPromptUserId { get; set; }

    /// <summary>
    ///     Вложения сообщения, упорядоченные по <see cref="DbChatMessageMedia.Order" />.
    ///     Удаляются вместе с сообщением каскадом на стороне базы.
    /// </summary>
    public ICollection<DbChatMessageMedia> Media { get; } = new List<DbChatMessageMedia>();
}

using System;
using System.Buffers;
using System.Globalization;
using System.Text;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.CommandDispatcher.Addressing;

/// <summary>
///     Правила, по которым сообщение считается обращением к боту.
/// </summary>
public static class BotAddressing
{
    /// <summary>
    ///     Адресовано ли сообщение боту.
    /// </summary>
    /// <remarks>
    ///     В личке с ботом адресовано всё. В группе - если текст или подпись начинаются с имени бота
    ///     отдельным словом, если в них есть упоминание бота (<c>@username</c>) или если это реплай
    ///     на сообщение бота. Остальные чаты (каналы) боту не пишут.
    /// </remarks>
    public static bool IsAddressedToBot(Message message, User self, string botName)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(self);
        return message.Chat.Type switch
        {
            ChatType.Private => true,
            ChatType.Group or ChatType.Supergroup =>
                StartsWithBotName(message.Text ?? message.Caption, botName)
                || MentionsBot(message.Text, message.Entities, self)
                || MentionsBot(message.Caption, message.CaptionEntities, self)
                || IsReplyToBot(message, self),
            _ => false
        };
    }

    /// <summary>
    ///     Начинается ли текст с имени бота как с отдельного слова.
    /// </summary>
    /// <remarks>
    ///     Имя сравнивается без учёта регистра. За ним должен идти конец текста или символ, который
    ///     не продолжает слово: «Альфа, привет» и «альфа?» - обращение, а «альфач» и «Альфа2» - нет.
    ///     Дефис или подчёркивание, за которыми слово продолжается, тоже склеивают слово: «Альфа-банк
    ///     опять упал» и «альфа-версия» - не обращение, иначе такая фраза списывала бы лимит автора
    ///     на запрос к LLM.
    /// </remarks>
    public static bool StartsWithBotName(string? text, string botName)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(botName))
        {
            return false;
        }

        var trimmed = text.AsSpan().TrimStart();
        if (!trimmed.StartsWith(botName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = trimmed[botName.Length..];
        if (rest.IsEmpty)
        {
            return true;
        }

        if (Rune.DecodeFromUtf16(rest, out var next, out var consumed) is not OperationStatus.Done)
        {
            // Битая суррогатная пара буквой не является - граница слова
            return true;
        }

        if (ContinuesWord(next))
        {
            return false;
        }

        if (IsWordJoiner(next)
            && Rune.DecodeFromUtf16(rest[consumed..], out var afterJoiner, out _) is OperationStatus.Done
            && ContinuesWord(afterJoiner))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Упоминается ли бот в тексте: через <c>@username</c> (entity <c>mention</c>) или ссылкой
    ///     на его аккаунт (entity <c>text_mention</c>).
    /// </summary>
    /// <param name="text">Текст или подпись сообщения.</param>
    /// <param name="entities">Разметка этого текста. Смещения в ней - в UTF-16 code units, как и индексы строки.</param>
    /// <param name="self">Сам бот.</param>
    public static bool MentionsBot(string? text, MessageEntity[]? entities, User self)
    {
        ArgumentNullException.ThrowIfNull(self);
        if (string.IsNullOrEmpty(text) || entities is null || entities.Length is 0)
        {
            return false;
        }

        foreach (var entity in entities)
        {
            switch (entity.Type)
            {
                case MessageEntityType.TextMention when entity.User?.Id == self.Id:
                    return true;
                case MessageEntityType.Mention when IsSelfMention(text, entity, self.Username):
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Реплай ли это на сообщение бота.
    /// </summary>
    /// <remarks>
    ///     В теме форума сообщение без явного реплая приходит реплаем на служебное сообщение
    ///     о создании темы - такой «реплай» обращением не считается.
    /// </remarks>
    public static bool IsReplyToBot(Message message, User self)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(self);
        return message.ReplyToMessage is { ForumTopicCreated: null } replied && replied.From?.Id == self.Id;
    }

    private static bool IsSelfMention(string text, MessageEntity entity, string? username)
    {
        if (string.IsNullOrEmpty(username)
            || entity.Offset < 0
            || entity.Length < 2
            || entity.Offset > text.Length - entity.Length)
        {
            return false;
        }

        var mention = text.AsSpan(entity.Offset, entity.Length);
        return mention[0] == '@' && mention[1..].Equals(username, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContinuesWord(Rune rune)
    {
        if (Rune.IsLetterOrDigit(rune))
        {
            return true;
        }

        // Комбинируемые знаки (ударение и т.п.) - часть буквы, за которой стоят
        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }

    private static bool IsWordJoiner(Rune rune)
    {
        // Дефис-минус, дефис и неразрывный дефис склеивают составные слова; тире (– и —) - нет
        return rune.Value is '-' or '‐' or '‑'
               || Rune.GetUnicodeCategory(rune) is UnicodeCategory.ConnectorPunctuation;
    }
}

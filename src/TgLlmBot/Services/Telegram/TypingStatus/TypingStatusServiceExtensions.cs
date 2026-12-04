using System;
using Telegram.Bot.Types;

namespace TgLlmBot.Services.Telegram.TypingStatus;

public static class TypingStatusServiceExtensions
{
    /// <summary>
    ///     Просит печатать там, где бот будет отвечать на сообщение: в теме форума - в той же теме,
    ///     в обычном чате - просто в чате.
    /// </summary>
    /// <remarks>
    ///     В обычном чате <see cref="Message.MessageThreadId" /> - ветка реплаев, а не тема: Telegram
    ///     её как тему не примет, поэтому она передаётся, только если <see cref="Message.IsTopicMessage" />.
    /// </remarks>
    public static TypingScope StartTyping(this ITypingStatusService typingStatusService, Message message)
    {
        ArgumentNullException.ThrowIfNull(typingStatusService);
        ArgumentNullException.ThrowIfNull(message);
        return typingStatusService.StartTyping(message.Chat.Id, message.IsTopicMessage ? message.MessageThreadId : null);
    }
}

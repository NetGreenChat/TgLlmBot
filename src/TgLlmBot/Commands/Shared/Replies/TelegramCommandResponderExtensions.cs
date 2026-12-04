using System;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Services.Resources;
using TgLlmBot.Utils;

namespace TgLlmBot.Commands.Shared.Replies;

public static class TelegramCommandResponderExtensions
{
    /// <summary>
    ///     Лимит длины текста сообщения Telegram.
    /// </summary>
    private const int MaxMessageLength = 4096;

    /// <summary>
    ///     Отвечает отказом в доступе: картинка «нет» с подписью.
    /// </summary>
    public static Task<Message> ReplyAccessDeniedAsync(
        this ITelegramCommandResponder responder,
        Message request,
        string caption,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(responder);
        return responder.ReplyWithPhotoAsync(request, EmbeddedResources.NoJpg, "no.jpg", caption, ParseMode.None, cancellationToken);
    }

    /// <summary>
    ///     Отвечает текстом исключения: владелец бота хочет видеть причину сбоя команды прямо в чате.
    /// </summary>
    /// <remarks>
    ///     Текст обрезается до лимита сообщения Telegram: длинное сообщение об ошибке (например,
    ///     с подробностями от базы) иначе не ушло бы вовсе.
    /// </remarks>
    public static Task<Message> ReplyWithErrorAsync(
        this ITelegramCommandResponder responder,
        Message request,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(responder);
        ArgumentNullException.ThrowIfNull(exception);
        var text = string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
        return responder.ReplyAsync(request, TextTruncation.Truncate(text, MaxMessageLength), ParseMode.None, cancellationToken);
    }
}

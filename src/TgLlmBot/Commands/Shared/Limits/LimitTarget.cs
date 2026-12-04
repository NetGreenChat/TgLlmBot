using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Telegram.Bot.Types;

namespace TgLlmBot.Commands.Shared.Limits;

/// <summary>
///     Кому ставится персональный лимит: автору сообщения, на которое ответили командой.
/// </summary>
public static class LimitTarget
{
    /// <summary>
    ///     Служебный пользователь Telegram: от его имени в группу приходят посты привязанного канала.
    /// </summary>
    public const long TelegramServiceUserId = 777000;

    /// <summary>
    ///     GroupAnonymousBot: от его имени пишут анонимные администраторы.
    /// </summary>
    public const long GroupAnonymousBotId = 1087968824;

    /// <summary>
    ///     Channel_Bot: от его имени пишут участники, выбравшие «писать от имени канала».
    /// </summary>
    public const long ChannelBotId = 136817688;

    /// <summary>
    ///     Достаёт получателя лимита из реплая команды.
    /// </summary>
    /// <remarks>
    ///     В теме форума сообщение без явного реплая приходит реплаем на служебное сообщение о создании
    ///     темы - это умолчание Telegram, а не выбор получателя. Получателем может быть только обычный
    ///     пользователь: лимит боту, анонимному администратору (за ним стоит сразу несколько человек),
    ///     каналу или служебному аккаунту Telegram ничего не ограничит.
    /// </remarks>
    /// <returns><see langword="false" />, если команда - не реплай на сообщение обычного пользователя.</returns>
    public static bool TryGetTarget(Message command, [NotNullWhen(true)] out User? target)
    {
        ArgumentNullException.ThrowIfNull(command);
        target = null;
        if (command.ReplyToMessage is not { ForumTopicCreated: null, SenderChat: null } replied
            || replied.From is not { } author
            || !IsRegularUser(author))
        {
            return false;
        }

        target = author;
        return true;
    }

    /// <summary>
    ///     Обычный ли это пользователь: не бот и не служебный аккаунт Telegram.
    /// </summary>
    public static bool IsRegularUser(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return !user.IsBot && user.Id is not (TelegramServiceUserId or GroupAnonymousBotId or ChannelBotId);
    }

    /// <summary>
    ///     Как назвать получателя в ответе: <c>@username</c>, а без него - имя.
    /// </summary>
    public static string Describe(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!string.IsNullOrWhiteSpace(user.Username))
        {
            return $"@{user.Username}";
        }

        var name = string.Join(' ', new[] { user.FirstName, user.LastName }.Where(static x => !string.IsNullOrWhiteSpace(x)));
        return string.IsNullOrWhiteSpace(name) ? $"#{user.Id}" : name;
    }
}

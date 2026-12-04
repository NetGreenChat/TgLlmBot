using System;
using System.Collections.Generic;

namespace TgLlmBot.Services.Telegram.RequestHandler;

public class DefaultTelegramRequestHandlerOptions
{
    /// <summary>
    ///     Пауза после неудачного <c>getUpdates</c> по умолчанию.
    /// </summary>
    public static readonly TimeSpan DefaultPollingErrorDelay = TimeSpan.FromSeconds(2);

    public DefaultTelegramRequestHandlerOptions(
        DateTimeOffset skipMessagesOlderThan,
        IReadOnlySet<long> allowedChatIds,
        TimeSpan? pollingErrorDelay = null)
    {
        ArgumentNullException.ThrowIfNull(allowedChatIds);
        var delay = pollingErrorDelay ?? DefaultPollingErrorDelay;
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        SkipMessagesOlderThan = skipMessagesOlderThan;
        AllowedChatIds = allowedChatIds;
        PollingErrorDelay = delay;
    }

    /// <summary>
    ///     Сообщения, отправленные раньше этого момента, пришли, пока бот не работал: они ложатся
    ///     в историю, но ни команды, ни запросы к LLM по ним не запускаются.
    /// </summary>
    public DateTimeOffset SkipMessagesOlderThan { get; }

    /// <summary>
    ///     Чаты, с которыми бот работает. Апдейты остальных чатов отбрасываются.
    /// </summary>
    public IReadOnlySet<long> AllowedChatIds { get; }

    /// <summary>
    ///     Пауза после неудачного <c>getUpdates</c>.
    /// </summary>
    /// <remarks>
    ///     Паузу между неудачными запросами Telegram.Bot оставляет обработчику ошибок. Без неё
    ///     пропавшая сеть, 5xx у Telegram или вторая копия бота (409) давали десятки тысяч запросов
    ///     и записей уровня Error в секунду.
    /// </remarks>
    public TimeSpan PollingErrorDelay { get; }
}

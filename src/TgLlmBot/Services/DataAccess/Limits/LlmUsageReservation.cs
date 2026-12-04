using System;

namespace TgLlmBot.Services.DataAccess.Limits;

/// <summary>
///     Занятое обращение к LLM из дневного лимита участника.
/// </summary>
/// <remarks>
///     Помнит, за какие сутки обращение списано: если запрос упадёт уже после полуночи,
///     вернуть обращение нужно в те сутки, из которых его взяли.
/// </remarks>
public sealed class LlmUsageReservation
{
    public LlmUsageReservation(long chatId, long userId, DateTime date)
    {
        ChatId = chatId;
        UserId = userId;
        Date = date;
    }

    public long ChatId { get; }

    public long UserId { get; }

    /// <summary>
    ///     Сутки (UTC), из лимита которых списано обращение.
    /// </summary>
    public DateTime Date { get; }
}

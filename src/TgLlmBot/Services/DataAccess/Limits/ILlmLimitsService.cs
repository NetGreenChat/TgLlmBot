using System.Threading;
using System.Threading.Tasks;

namespace TgLlmBot.Services.DataAccess.Limits;

public interface ILlmLimitsService
{
    /// <summary>
    ///     Атомарно занимает одно обращение к LLM из дневного лимита участника.
    /// </summary>
    /// <returns>
    ///     Бронь, которую можно вернуть через <see cref="RefundAsync" />, если запрос так и не
    ///     дошёл до ответа, либо <see langword="null" />, если лимит исчерпан.
    /// </returns>
    /// <remarks>
    ///     Проверка и списание - одна операция в базе: два одновременных запроса не проскочат
    ///     в последнее свободное обращение вдвоём.
    /// </remarks>
    Task<LlmUsageReservation?> TryConsumeAsync(long chatId, long userId, CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает занятое обращение: ответа пользователь так и не получил.
    /// </summary>
    Task RefundAsync(LlmUsageReservation reservation, CancellationToken cancellationToken);

    Task SetDailyLimitsAsync(long chatId, long userId, int limit, CancellationToken cancellationToken);

    Task SetChatDailyLimitAsync(long chatId, int limit, CancellationToken cancellationToken);

    /// <summary>
    ///     Снимает персональный лимит участника: дальше действует общечатовый, если он задан.
    /// </summary>
    Task RemoveDailyLimitAsync(long chatId, long userId, CancellationToken cancellationToken);

    /// <summary>
    ///     Снимает общечатовый лимит: дальше действуют только персональные.
    /// </summary>
    Task RemoveChatDailyLimitAsync(long chatId, CancellationToken cancellationToken);
}

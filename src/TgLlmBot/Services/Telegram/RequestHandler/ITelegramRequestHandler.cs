using System;
using System.Threading.Tasks;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.Services.Telegram.RequestHandler;

/// <summary>
///     Обработчики событий приёма апдейтов <c>TelegramBotClient</c>.
/// </summary>
/// <remarks>
///     Telegram.Bot ждёт обработчик каждого апдейта и только потом запрашивает следующие, а исключение
///     из обработчика сообщения (даже <see cref="OperationCanceledException" />) останавливает его цикл
///     приёма. Поэтому обработчики не выпускают наружу ничего, кроме отмены при остановке приложения.
/// </remarks>
public interface ITelegramRequestHandler
{
    /// <summary>
    ///     Новое сообщение или правка: в разрешённом чате ложится в историю, а на свежее новое
    ///     сообщение бот ещё и отвечает.
    /// </summary>
    Task OnMessageAsync(Message message, UpdateType type);

    /// <summary>
    ///     Ошибка приёма апдейтов или обработчика.
    /// </summary>
    Task OnErrorAsync(Exception exception, HandleErrorSource source);

    /// <summary>
    ///     Апдейт без сообщения - из них разбираются только изменения участников чата (<c>chat_member</c>).
    /// </summary>
    Task OnUpdateAsync(Update update);
}

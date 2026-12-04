using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.CommandDispatcher;

public interface ITelegramCommandDispatcher
{
    /// <summary>
    ///     Сохраняет сообщение разрешённого чата в историю и, если <paramref name="mode" /> позволяет,
    ///     выполняет команду или ставит запрос к LLM.
    /// </summary>
    /// <param name="message">Сообщение или его правка.</param>
    /// <param name="type">Тип апдейта, с которым пришло сообщение.</param>
    /// <param name="mode">Отвечать ли на сообщение или только сохранить его.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    Task HandleMessageAsync(
        Message message,
        UpdateType type,
        MessageDispatchMode mode,
        CancellationToken cancellationToken);
}

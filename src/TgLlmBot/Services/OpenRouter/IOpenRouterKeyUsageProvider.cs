using System.Threading;
using System.Threading.Tasks;
using TgLlmBot.Services.OpenRouter.Models;

namespace TgLlmBot.Services.OpenRouter;

/// <summary>
///     Статистика ключа платной LLM (формат OpenRouter: <c>GET /key</c>).
/// </summary>
public interface IOpenRouterKeyUsageProvider
{
    /// <summary>
    ///     Возвращает статистику ключа. Свежий результат несколько секунд отдаётся из кэша.
    /// </summary>
    /// <exception cref="System.TimeoutException">Сервер не ответил вовремя.</exception>
    /// <exception cref="System.Net.Http.HttpRequestException">Сервер недоступен или ответил ошибкой.</exception>
    Task<OpenRouterStats> GetOpenRouterKeyUsageAsync(CancellationToken cancellationToken);
}

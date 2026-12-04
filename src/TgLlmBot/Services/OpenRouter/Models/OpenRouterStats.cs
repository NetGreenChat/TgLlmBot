namespace TgLlmBot.Services.OpenRouter.Models;

/// <summary>
///     Статистика ключа LLM в долларах.
/// </summary>
public class OpenRouterStats
{
    public OpenRouterStats(decimal usage, decimal? remaining, decimal? limit)
    {
        Usage = usage;
        Remaining = remaining;
        Limit = limit;
    }

    /// <summary>
    ///     Потрачено за всё время.
    /// </summary>
    public decimal Usage { get; }

    /// <summary>
    ///     Осталось от лимита; <see langword="null" />, если у ключа нет лимита.
    /// </summary>
    public decimal? Remaining { get; }

    /// <summary>
    ///     Лимит ключа; <see langword="null" />, если лимита нет.
    /// </summary>
    public decimal? Limit { get; }
}

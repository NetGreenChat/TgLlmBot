using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.OpenRouter;
using TgLlmBot.Services.OpenRouter.Models;

namespace TgLlmBot.Commands.Usage;

/// <summary>
///     Статистика ключа платной LLM. Регистрируется, только если LLM помечена платной (<c>Llm:IsPaid</c>).
/// </summary>
public class UsageCommandHandler : AbstractCommandHandler<UsageCommand>
{
    private readonly IOpenRouterKeyUsageProvider _keyUsageProvider;
    private readonly ITelegramCommandResponder _responder;

    public UsageCommandHandler(
        IOpenRouterKeyUsageProvider keyUsageProvider,
        ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(keyUsageProvider);
        ArgumentNullException.ThrowIfNull(responder);
        _keyUsageProvider = keyUsageProvider;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(UsageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        OpenRouterStats stats;
        try
        {
            stats = await _keyUsageProvider.GetOpenRouterKeyUsageAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _responder.ReplyWithErrorAsync(command.Message, ex, cancellationToken);
            return;
        }

        await _responder.ReplyAsync(command.Message, FormatStats(stats), ParseMode.None, cancellationToken);
    }

    /// <summary>
    ///     Текст ответа со статистикой ключа.
    /// </summary>
    public static string FormatStats(OpenRouterStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var builder = new StringBuilder();
        builder.Append("Лимит (текущий): ").AppendLine(stats.Limit is { } limit ? FormatUsd(limit) : "не задан");
        builder.Append("Осталось (от текущего лимита): ").AppendLine(stats.Remaining is { } remaining ? FormatUsd(remaining) : "без ограничений");
        builder.Append("Использовано (за всё время): ").Append(FormatUsd(stats.Usage));
        return builder.ToString();
    }

    private static string FormatUsd(decimal value)
    {
        return value.ToString("F3", CultureInfo.InvariantCulture) + " USD";
    }
}

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.ResetPersonalSystemPrompt;

public class ResetPersonalSystemPromptCommandHandler : AbstractCommandHandler<ResetPersonalSystemPromptCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public ResetPersonalSystemPromptCommandHandler(ISystemPromptService systemPrompt, ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(responder);
        _systemPrompt = systemPrompt;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(ResetPersonalSystemPromptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (command.Message.From is not { } from)
            {
                await _responder.ReplyAsync(command.Message, "❌ Не удалось сбросить персональный системный промпт", ParseMode.None, cancellationToken);
                return;
            }

            await _systemPrompt.ResetUserChatPromptAsync(command.Message.Chat.Id, from.Id, cancellationToken);
            await _responder.ReplyAsync(command.Message, "👌 Теперь для общения с тобой использую стандартный системный промпт", ParseMode.None, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _responder.ReplyWithErrorAsync(command.Message, ex, cancellationToken);
        }
    }
}

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Admins;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.ResetChatSystemPrompt;

public class ResetChatSystemPromptCommandHandler : AbstractCommandHandler<ResetChatSystemPromptCommand>
{
    private readonly IChatAdminVerifier _adminVerifier;
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public ResetChatSystemPromptCommandHandler(
        ISystemPromptService systemPrompt,
        IChatAdminVerifier adminVerifier,
        ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(adminVerifier);
        ArgumentNullException.ThrowIfNull(responder);
        _systemPrompt = systemPrompt;
        _adminVerifier = adminVerifier;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(ResetChatSystemPromptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!await _adminVerifier.IsAdminAsync(command.Message, cancellationToken))
            {
                await _responder.ReplyAccessDeniedAsync(command.Message, "❌ Только администраторы могут менять системный промпт чата", cancellationToken);
                return;
            }

            await _systemPrompt.ResetChatPromptAsync(command.Message.Chat.Id, cancellationToken);
            await _responder.ReplyAsync(command.Message, "👌 Теперь для чата использую стандартный системный промпт", ParseMode.None, cancellationToken);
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

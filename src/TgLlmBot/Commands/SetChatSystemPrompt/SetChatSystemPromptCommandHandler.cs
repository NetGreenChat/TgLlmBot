using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Admins;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.SetChatSystemPrompt;

public class SetChatSystemPromptCommandHandler : AbstractCommandHandler<SetChatSystemPromptCommand>
{
    private readonly IChatAdminVerifier _adminVerifier;
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public SetChatSystemPromptCommandHandler(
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
    public override async Task HandleAsync(SetChatSystemPromptCommand command, CancellationToken cancellationToken)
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

            if (string.IsNullOrWhiteSpace(command.Arguments))
            {
                // Пустая команда раньше молча сбрасывала промпт и отвечала "успешно изменён"
                await _responder.ReplyAsync(
                    command.Message,
                    $"⚠️ Напиши текст промпта после команды, например: {CommandNames.SetChatPrompt} общайся на древнерусском. Сбросить промпт чата - {CommandNames.ResetChatPrompt}",
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            await _systemPrompt.SetChatPromptAsync(command.Message.Chat.Id, command.Arguments, cancellationToken);
            await _responder.ReplyAsync(command.Message, "✅ Системный промпт чата успешно изменён", ParseMode.None, cancellationToken);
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

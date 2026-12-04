using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.SetPersonalSystemPrompt;

public class SetPersonalSystemPromptCommandHandler : AbstractCommandHandler<SetPersonalSystemPromptCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public SetPersonalSystemPromptCommandHandler(ISystemPromptService systemPrompt, ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(responder);
        _systemPrompt = systemPrompt;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(SetPersonalSystemPromptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (string.IsNullOrWhiteSpace(command.Arguments))
            {
                await _responder.ReplyAsync(
                    command.Message,
                    $"⚠️ Напиши текст промпта после команды, например: {CommandNames.SetPersonalPrompt} отвечай кратко. Сбросить персональный промпт - {CommandNames.ResetPersonalPrompt}",
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            if (command.Message.From is not { } from)
            {
                await _responder.ReplyAsync(command.Message, "❌ Не удалось поменять персональный системный промпт", ParseMode.None, cancellationToken);
                return;
            }

            await _systemPrompt.SetUserChatPromptAsync(command.Message.Chat.Id, from.Id, command.Arguments, cancellationToken);
            await _responder.ReplyAsync(command.Message, "✅ Персональный системный промпт успешно изменён", ParseMode.None, cancellationToken);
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

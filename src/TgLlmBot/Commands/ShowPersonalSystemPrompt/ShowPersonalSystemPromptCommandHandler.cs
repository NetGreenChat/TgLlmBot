using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.ShowPersonalSystemPrompt;

public class ShowPersonalSystemPromptCommandHandler : AbstractCommandHandler<ShowPersonalSystemPromptCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public ShowPersonalSystemPromptCommandHandler(ISystemPromptService systemPrompt, ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(responder);
        _systemPrompt = systemPrompt;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(ShowPersonalSystemPromptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        if (command.Message.From is not { } from)
        {
            return;
        }

        try
        {
            var personalPrompt = await _systemPrompt.GetUserChatPromptAsync(command.Message.Chat.Id, from.Id, cancellationToken);
            if (personalPrompt.IsFailed)
            {
                await _responder.ReplyAsync(command.Message, "🤷 Персональный системный промпт не задан", ParseMode.None, cancellationToken);
                return;
            }

            await _responder.ReplyAsync(command.Message, "✅ Используется персональный системный промпт", ParseMode.None, cancellationToken);
            // Промпт показываем как есть, простым текстом: это пользовательский текст, а не разметка,
            // и конвертер Markdown мог бы его исказить или раздуть экранированием сверх лимита сообщения
            await _responder.ReplyAsync(command.Message, personalPrompt.Value, ParseMode.None, cancellationToken);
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

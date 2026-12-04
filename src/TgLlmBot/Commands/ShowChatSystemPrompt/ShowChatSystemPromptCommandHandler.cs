using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.SystemPrompts;

namespace TgLlmBot.Commands.ShowChatSystemPrompt;

public class ShowChatSystemPromptCommandHandler : AbstractCommandHandler<ShowChatSystemPromptCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly ISystemPromptService _systemPrompt;

    public ShowChatSystemPromptCommandHandler(ISystemPromptService systemPrompt, ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(responder);
        _systemPrompt = systemPrompt;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(ShowChatSystemPromptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var chatPrompt = await _systemPrompt.GetChatPromptAsync(command.Message.Chat.Id, cancellationToken);
            if (chatPrompt.IsFailed)
            {
                await _responder.ReplyAsync(command.Message, "🤷 Чат не использует кастомный системный промпт", ParseMode.None, cancellationToken);
                return;
            }

            await _responder.ReplyAsync(command.Message, "✅ Чат использует кастомный системный промпт", ParseMode.None, cancellationToken);
            // Промпт показываем как есть, простым текстом: это пользовательский текст, а не разметка,
            // и конвертер Markdown мог бы его исказить или раздуть экранированием сверх лимита сообщения
            await _responder.ReplyAsync(command.Message, chatPrompt.Value, ParseMode.None, cancellationToken);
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

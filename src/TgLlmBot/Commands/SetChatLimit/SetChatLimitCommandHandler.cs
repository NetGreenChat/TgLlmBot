using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Admins;
using TgLlmBot.Commands.Shared.Limits;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.DataAccess.Limits;

namespace TgLlmBot.Commands.SetChatLimit;

public class SetChatLimitCommandHandler : AbstractCommandHandler<SetChatLimitCommand>
{
    private readonly IChatAdminVerifier _adminVerifier;
    private readonly ILlmLimitsService _limitsService;
    private readonly ITelegramCommandResponder _responder;

    public SetChatLimitCommandHandler(
        ILlmLimitsService limitsService,
        IChatAdminVerifier adminVerifier,
        ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(limitsService);
        ArgumentNullException.ThrowIfNull(adminVerifier);
        ArgumentNullException.ThrowIfNull(responder);
        _limitsService = limitsService;
        _adminVerifier = adminVerifier;
        _responder = responder;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public override async Task HandleAsync(SetChatLimitCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!await _adminVerifier.IsAdminAsync(command.Message, cancellationToken))
            {
                await _responder.ReplyAccessDeniedAsync(command.Message, "❌ Только администраторы могут менять лимиты", cancellationToken);
                return;
            }

            if (!DailyLimitArgument.TryParse(command.Arguments, out var limit))
            {
                await _responder.ReplyAsync(
                    command.Message,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"⚠️ Не удалось распарсить лимит. Нужно указать целое число от 0 до {int.MaxValue} или {DailyLimitArgument.RemoveKeyword}, чтобы снять лимит (например: {CommandNames.SetChatLimit} 5)"),
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            var chatId = command.Message.Chat.Id;
            if (limit.IsRemoval)
            {
                await _limitsService.RemoveChatDailyLimitAsync(chatId, cancellationToken);
                await _responder.ReplyAsync(command.Message, "✅ Общий лимит чата снят", ParseMode.None, cancellationToken);
                return;
            }

            await _limitsService.SetChatDailyLimitAsync(chatId, limit.Limit.Value, cancellationToken);
            await _responder.ReplyAsync(
                command.Message,
                string.Create(CultureInfo.InvariantCulture, $"✅ Для всех участников чата установлен лимит - {limit.Limit.Value:D}"),
                ParseMode.None,
                cancellationToken);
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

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

namespace TgLlmBot.Commands.SetLimit;

public class SetLimitCommandHandler : AbstractCommandHandler<SetLimitCommand>
{
    private readonly IChatAdminVerifier _adminVerifier;
    private readonly ILlmLimitsService _limitsService;
    private readonly ITelegramCommandResponder _responder;

    public SetLimitCommandHandler(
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
    public override async Task HandleAsync(SetLimitCommand command, CancellationToken cancellationToken)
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
                        $"⚠️ Не удалось распарсить лимит. Нужно указать целое число от 0 до {int.MaxValue} или {DailyLimitArgument.RemoveKeyword}, чтобы снять лимит (например: {CommandNames.SetLimit} 5)"),
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            if (!LimitTarget.TryGetTarget(command.Message, out var target))
            {
                await _responder.ReplyAsync(
                    command.Message,
                    "⚠️ Лимиты устанавливаются реплаем на сообщение участника, которому нужно установить лимит (не бота и не анонимного администратора)",
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            var chatId = command.Message.Chat.Id;
            if (limit.IsRemoval)
            {
                await _limitsService.RemoveDailyLimitAsync(chatId, target.Id, cancellationToken);
                await _responder.ReplyAsync(
                    command.Message,
                    $"✅ Персональный лимит для пользователя {LimitTarget.Describe(target)} снят",
                    ParseMode.None,
                    cancellationToken);
                return;
            }

            await _limitsService.SetDailyLimitsAsync(chatId, target.Id, limit.Limit.Value, cancellationToken);
            await _responder.ReplyAsync(
                command.Message,
                string.Create(CultureInfo.InvariantCulture, $"✅ Для пользователя {LimitTarget.Describe(target)} установлен лимит - {limit.Limit.Value:D}"),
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

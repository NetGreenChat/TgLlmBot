using System;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;

namespace TgLlmBot.Commands.Ping;

public class PingCommandHandler : AbstractCommandHandler<PingCommand>
{
    private readonly ITelegramCommandResponder _responder;

    public PingCommandHandler(ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        _responder = responder;
    }

    public override async Task HandleAsync(PingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        await _responder.ReplyAsync(command.Message, "Pong", ParseMode.None, cancellationToken);
    }
}

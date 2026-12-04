using System;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;

namespace TgLlmBot.Commands.Repo;

public class RepoCommandHandler : AbstractCommandHandler<RepoCommand>
{
    private const string RepositoryUrl = "https://github.com/NetGreenChat/TgLlmBot";

    private readonly ITelegramCommandResponder _responder;

    public RepoCommandHandler(ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        _responder = responder;
    }

    public override async Task HandleAsync(RepoCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        await _responder.ReplyAsync(command.Message, RepositoryUrl, ParseMode.None, cancellationToken);
    }
}

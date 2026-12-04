using System;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Services.Telegram.Markdown;

namespace TgLlmBot.Commands.Model;

public class ModelCommandHandler : AbstractCommandHandler<ModelCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly string _response;

    public ModelCommandHandler(
        ModelCommandHandlerOptions options,
        ITelegramCommandResponder responder,
        ITelegramMarkdownConverter markdownConverter)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(responder);
        ArgumentNullException.ThrowIfNull(markdownConverter);
        _response = markdownConverter.ConvertToSolidTelegramMarkdown(ModelInfoFormatter.Build(options));
        _responder = responder;
    }

    public override async Task HandleAsync(ModelCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        await _responder.ReplyAsync(command.Message, _response, ParseMode.MarkdownV2, cancellationToken);
    }
}

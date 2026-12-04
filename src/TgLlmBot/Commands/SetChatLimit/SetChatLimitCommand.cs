using System;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;

namespace TgLlmBot.Commands.SetChatLimit;

public class SetChatLimitCommand : AbstractCommand
{
    public SetChatLimitCommand(Message message, UpdateType type, User self, string arguments) : base(message, type)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(arguments);
        Self = self;
        Arguments = arguments;
    }

    public User Self { get; }

    /// <summary>
    ///     Значение лимита, как его написали после имени команды: число, <c>off</c> или <c>-1</c>.
    ///     Пустая строка, если ничего не написали.
    /// </summary>
    public string Arguments { get; }
}

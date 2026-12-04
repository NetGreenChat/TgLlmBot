using System;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;

namespace TgLlmBot.Commands.Sticker;

public class SendStickerCommand : AbstractCommand
{
    public SendStickerCommand(Message message, UpdateType type, User self, string arguments) : base(message, type)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(arguments);
        Self = self;
        Arguments = arguments;
    }

    public User Self { get; }

    /// <summary>
    ///     Название стикера, как его написали после имени команды. Пустая строка, если ничего не написали.
    /// </summary>
    public string Arguments { get; }
}

using System;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;

namespace TgLlmBot.Commands.SetPersonalSystemPrompt;

public class SetPersonalSystemPromptCommand : AbstractCommand
{
    public SetPersonalSystemPromptCommand(Message message, UpdateType type, User self, string arguments) : base(message, type)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(arguments);
        Self = self;
        Arguments = arguments;
    }

    public User Self { get; }

    /// <summary>
    ///     Текст нового персонального системного промпта - всё, что написано после имени команды.
    ///     Пустая строка, если текста нет.
    /// </summary>
    public string Arguments { get; }
}

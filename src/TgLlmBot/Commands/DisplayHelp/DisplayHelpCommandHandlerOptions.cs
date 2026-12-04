using System;

namespace TgLlmBot.Commands.DisplayHelp;

public class DisplayHelpCommandHandlerOptions
{
    public DisplayHelpCommandHandlerOptions(string botName, bool isUsageAvailable)
    {
        if (string.IsNullOrWhiteSpace(botName))
        {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(botName));
        }

        BotName = botName;
        IsUsageAvailable = isUsageAvailable;
    }

    public string BotName { get; }

    /// <summary>
    ///     Есть ли команда <c>!usage</c>: только у платной LLM (<c>Llm:IsPaid</c>).
    /// </summary>
    public bool IsUsageAvailable { get; }
}

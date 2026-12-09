using System;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

public class DefaultLlmChatHandlerOptions
{
    public DefaultLlmChatHandlerOptions(string botName, string defaultResponse, bool cjkGuard)
    {
        if (string.IsNullOrWhiteSpace(botName))
        {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(botName));
        }

        if (string.IsNullOrWhiteSpace(defaultResponse))
        {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(defaultResponse));
        }

        BotName = botName;
        DefaultResponse = defaultResponse;
        CjkGuard = cjkGuard;
    }

    public string BotName { get; }

    public string DefaultResponse { get; }

    /// <summary>
    ///     Просить сервер модели не пускать CJK-токены в ответы, которым китайский, японский
    ///     и корейский не нужны (см. <see cref="TgLlmBot.Services.Llm.CjkText" />).
    /// </summary>
    public bool CjkGuard { get; }
}

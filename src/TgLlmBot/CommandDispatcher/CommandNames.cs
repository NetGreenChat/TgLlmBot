namespace TgLlmBot.CommandDispatcher;

/// <summary>
///     Имена команд бота - ключи таблицы маршрутизации диспетчера. Сравниваются с первым словом
///     сообщения целиком и без учёта регистра.
/// </summary>
public static class CommandNames
{
    public const string Help = "!help";

    public const string Ping = "!ping";

    public const string Repo = "!repo";

    public const string Model = "!model";

    /// <summary>
    ///     Есть, только если LLM помечена платной (<c>Llm:IsPaid</c>).
    /// </summary>
    public const string Usage = "!usage";

    public const string SetChatPrompt = "!chat_role";

    public const string ResetChatPrompt = "!chat_role_reset";

    public const string ShowChatPrompt = "!chat_role_show";

    public const string SetPersonalPrompt = "!personal_role";

    public const string ResetPersonalPrompt = "!personal_role_reset";

    public const string ShowPersonalPrompt = "!personal_role_show";

    public const string SetLimit = "!set_limit";

    public const string SetChatLimit = "!set_chat_limit";

    public const string Sticker = "!sticker";
}

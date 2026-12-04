using System;

namespace TgLlmBot.CommandDispatcher.Parsing;

/// <summary>
///     Команда бота, разобранная из текста сообщения.
/// </summary>
public sealed class ParsedTelegramCommand
{
    public ParsedTelegramCommand(string name, string arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(arguments);
        Name = name;
        Arguments = arguments;
    }

    /// <summary>
    ///     Имя команды вместе с префиксом, в нижнем регистре и без суффикса <c>@username</c>:
    ///     например, <c>!chat_role</c>.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     Аргументы - остаток исходного текста после имени команды без пробелов по краям.
    ///     Регистр и переводы строк сохраняются как есть. Пустая строка, если аргументов нет.
    /// </summary>
    public string Arguments { get; }
}

using System;
using System.Diagnostics.CodeAnalysis;

namespace TgLlmBot.CommandDispatcher.Parsing;

/// <summary>
///     Разбор текста сообщения как команды бота вида <c>!имя@username аргументы</c>.
/// </summary>
/// <remarks>
///     Разбор один на всех: диспетчер сверяет имя с таблицей команд, а обработчик получает аргументы
///     уже отделёнными от имени. Пока каждый обработчик сам срезал свой префикс с исходного текста,
///     <c>!chat_role_show please</c> сохранял промпт чата <c>_show please</c>, а <c>!Chat_Role ...</c> -
///     сам текст команды: диспетчер сравнивал команды без учёта регистра, а обработчики срезали
///     префикс с учётом регистра.
/// </remarks>
public static class TelegramCommandParser
{
    /// <summary>
    ///     Символ, с которого начинается команда.
    /// </summary>
    public const char CommandPrefix = '!';

    /// <summary>
    ///     Пытается разобрать текст сообщения как команду этого бота.
    /// </summary>
    /// <remarks>
    ///     Имя команды - первое слово текста (до первого пробельного символа), сравнивается без учёта
    ///     регистра. Суффикс <c>@username</c> у имени отрезается, только если он называет этого бота:
    ///     <c>!help@OtherBot</c> адресована другому боту и командой этого бота не считается.
    /// </remarks>
    /// <param name="text">Текст сообщения.</param>
    /// <param name="botUsername">Username бота без <c>@</c>.</param>
    /// <param name="command">Разобранная команда.</param>
    /// <returns>
    ///     <see langword="false" />, если текст не начинается с <see cref="CommandPrefix" />, имя команды
    ///     пустое или команда адресована другому боту.
    /// </returns>
    public static bool TryParse(string? text, string? botUsername, [NotNullWhen(true)] out ParsedTelegramCommand? command)
    {
        command = null;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var trimmed = text.AsSpan().TrimStart();
        if (trimmed.IsEmpty || trimmed[0] != CommandPrefix)
        {
            return false;
        }

        var tokenLength = IndexOfWhiteSpace(trimmed);
        var token = tokenLength < 0 ? trimmed : trimmed[..tokenLength];
        var arguments = tokenLength < 0 ? ReadOnlySpan<char>.Empty : trimmed[tokenLength..].Trim();

        var at = token.IndexOf('@');
        var name = at < 0 ? token : token[..at];
        if (at >= 0)
        {
            var addressee = token[(at + 1)..];
            if (string.IsNullOrEmpty(botUsername) || !addressee.Equals(botUsername, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        // Одинокий "!" - не команда
        if (name.Length < 2)
        {
            return false;
        }

        command = new(name.ToString().ToLowerInvariant(), arguments.ToString());
        return true;
    }

    private static int IndexOfWhiteSpace(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        return -1;
    }
}

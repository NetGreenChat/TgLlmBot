using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TgLlmBot.Commands.Shared.Limits;

/// <summary>
///     Аргумент команд <c>!set_limit</c> и <c>!set_chat_limit</c>: новый дневной лимит обращений к LLM
///     или его снятие.
/// </summary>
public sealed class DailyLimitArgument
{
    /// <summary>
    ///     Слово, которым лимит снимают.
    /// </summary>
    public const string RemoveKeyword = "off";

    /// <summary>
    ///     Число, которым лимит тоже можно снять.
    /// </summary>
    public const string RemoveNumber = "-1";

    private DailyLimitArgument(int? limit)
    {
        Limit = limit;
    }

    /// <summary>
    ///     Аргумент «снять лимит».
    /// </summary>
    public static DailyLimitArgument Removal { get; } = new(null);

    /// <summary>
    ///     Сколько обращений к LLM в сутки разрешить; <see langword="null" />, если лимит снимается.
    /// </summary>
    public int? Limit { get; }

    /// <summary>
    ///     Лимит снимается.
    /// </summary>
    [MemberNotNullWhen(false, nameof(Limit))]
    public bool IsRemoval => Limit is null;

    /// <summary>
    ///     Создаёт аргумент «установить лимит».
    /// </summary>
    public static DailyLimitArgument Set(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return new(limit);
    }

    /// <summary>
    ///     Разбирает аргумент команды: целое число от 0 до <see cref="int.MaxValue" />, либо
    ///     <see cref="RemoveKeyword" /> (без учёта регистра) или <see cref="RemoveNumber" /> - снять лимит.
    /// </summary>
    /// <returns><see langword="false" />, если аргумент пустой или это не лимит.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out DailyLimitArgument? argument)
    {
        argument = null;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (value.Equals(RemoveKeyword, StringComparison.OrdinalIgnoreCase) || value.Equals(RemoveNumber, StringComparison.Ordinal))
        {
            argument = Removal;
            return true;
        }

        // Только цифры: ни знака, ни разделителей, ни пробелов внутри
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit))
        {
            argument = Set(limit);
            return true;
        }

        return false;
    }
}

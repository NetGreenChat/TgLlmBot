namespace TgLlmBot.Configuration.Options.Validation;

/// <summary>
///     Плейсхолдеры из примера настроек вида <c>&lt;BOT_TOKEN_HERE&gt;</c>.
/// </summary>
/// <remarks>
///     Плейсхолдер проходил валидацию как обычная непустая строка, и первый запуск падал уже на
///     обращении к сервису - с 401 вместо понятного сообщения о том, что значение не задано.
/// </remarks>
public static class ConfigurationPlaceholders
{
    /// <summary>
    ///     Плейсхолдер ли это: значение целиком в угловых скобках, например <c>&lt;YOUR_GITHUB_PAT&gt;</c>.
    /// </summary>
    public static bool IsPlaceholder(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is { Length: > 2 } && trimmed[0] == '<' && trimmed[^1] == '>';
    }
}

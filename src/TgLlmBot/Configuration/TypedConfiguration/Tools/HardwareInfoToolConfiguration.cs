using System;
using TgLlmBot.Configuration.Options.Tools;
using TgLlmBot.Configuration.Options.Validation;

namespace TgLlmBot.Configuration.TypedConfiguration.Tools;

public class HardwareInfoToolConfiguration
{
    private HardwareInfoToolConfiguration(string description)
    {
        Description = description;
    }

    /// <summary>
    ///     Описание машины - им инструмент и отвечает.
    /// </summary>
    public string Description { get; }

    /// <param name="options">Настройки инструмента.</param>
    /// <param name="section">Путь к ним в конфигурации - для сообщения об ошибке.</param>
    /// <returns>Настройки инструмента или <see langword="null" />, если он выключен.</returns>
    public static HardwareInfoToolConfiguration? Convert(HardwareInfoToolOptions? options, string section)
    {
        if (options is null || !options.Enabled)
        {
            return null;
        }

        var description = options.Description?.Trim();
        if (string.IsNullOrEmpty(description) || ConfigurationPlaceholders.IsPlaceholder(description))
        {
            // Включённый инструмент без описания хуже выключенного: модель вызвала бы его и получила пустоту
            throw new ArgumentException(
                $"The hardware info tool is enabled but {section}:{nameof(HardwareInfoToolOptions.Description)} is empty or still holds a placeholder. "
                + $"Describe the machine there or disable {section}:{nameof(HardwareInfoToolOptions.Enabled)}.",
                nameof(options));
        }

        return new(description);
    }
}

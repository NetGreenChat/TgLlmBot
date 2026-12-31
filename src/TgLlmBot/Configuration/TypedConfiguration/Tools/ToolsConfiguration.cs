using TgLlmBot.Configuration.Options.Tools;

namespace TgLlmBot.Configuration.TypedConfiguration.Tools;

public class ToolsConfiguration
{
    private ToolsConfiguration(
        HardwareInfoToolConfiguration? botHardware,
        HardwareInfoToolConfiguration? inferenceHardware)
    {
        BotHardware = botHardware;
        InferenceHardware = inferenceHardware;
    }

    /// <summary>
    ///     Описание машины, на которой запущен сам бот, или <see langword="null" />, если инструмент выключен.
    /// </summary>
    public HardwareInfoToolConfiguration? BotHardware { get; }

    /// <summary>
    ///     Описание машины с инференс-движком или <see langword="null" />, если инструмент выключен.
    /// </summary>
    public HardwareInfoToolConfiguration? InferenceHardware { get; }

    /// <summary>
    ///     Без секции <c>Tools</c> оба инструмента выключены.
    /// </summary>
    public static ToolsConfiguration Convert(ToolsOptions? options)
    {
        return new(
            HardwareInfoToolConfiguration.Convert(options?.BotHardware, $"Tools:{nameof(ToolsOptions.BotHardware)}"),
            HardwareInfoToolConfiguration.Convert(options?.InferenceHardware, $"Tools:{nameof(ToolsOptions.InferenceHardware)}"));
    }
}

namespace TgLlmBot.Configuration.Options.Tools;

/// <summary>
///     Инструменты, которые бот отдаёт модели сам, без MCP-серверов.
/// </summary>
public class ToolsOptions
{
    /// <summary>
    ///     Описание машины, на которой запущен сам бот.
    /// </summary>
    public HardwareInfoToolOptions? BotHardware { get; set; }

    /// <summary>
    ///     Описание машины, на которой работает инференс-движок с моделью.
    /// </summary>
    public HardwareInfoToolOptions? InferenceHardware { get; set; }
}

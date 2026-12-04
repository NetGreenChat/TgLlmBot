using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using TgLlmBot.Configuration.Options.DataAccess;
using TgLlmBot.Configuration.Options.Llm;
using TgLlmBot.Configuration.Options.Mcp;
using TgLlmBot.Configuration.Options.Telegram;

namespace TgLlmBot.Configuration.Options;

[SuppressMessage("ReSharper", "PreferConcreteValueOverDefault")]
public class ApplicationOptions
{
    [Required]
    public TelegramOptions Telegram { get; set; } = default!;

    [Required]
    public LlmOptions Llm { get; set; } = default!;

    [Required]
    public DataAccessOptions DataAccess { get; set; } = default!;

    /// <summary>
    ///     MCP-серверы с инструментами для LLM. Необязательны: без секции бот работает без инструментов.
    /// </summary>
    public McpOptions? Mcp { get; set; }
}

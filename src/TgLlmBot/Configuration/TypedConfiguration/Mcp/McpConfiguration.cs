using TgLlmBot.Configuration.Options.Mcp;

namespace TgLlmBot.Configuration.TypedConfiguration.Mcp;

public class McpConfiguration
{
    private McpConfiguration(
        McpGithubConfiguration? github,
        McpExaConfiguration? exa)
    {
        Github = github;
        Exa = exa;
    }

    public McpGithubConfiguration? Github { get; }

    public McpExaConfiguration? Exa { get; }

    /// <summary>
    ///     Без секции <c>Mcp</c> MCP-серверов нет вовсе - бот работает без инструментов.
    /// </summary>
    public static McpConfiguration Convert(McpOptions? options)
    {
        if (options is null)
        {
            return new(null, null);
        }

        var github = McpGithubConfiguration.Convert(options.Github);
        var exa = McpExaConfiguration.Convert(options.Exa);
        return new(github, exa);
    }
}

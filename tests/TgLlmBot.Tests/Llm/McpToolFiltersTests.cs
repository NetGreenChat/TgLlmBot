using ModelContextProtocol.Protocol;
using TgLlmBot.Services.Mcp.Tools;

namespace TgLlmBot.Tests.Llm;

public class McpToolFiltersTests
{
    [Fact]
    public void IsReadOnly_AcceptsOnlyExplicitReadOnlyHint()
    {
        Assert.True(McpToolFilters.IsReadOnly(new Tool
        {
            Name = "get_file_contents",
            Annotations = new()
            {
                ReadOnlyHint = true
            }
        }));
        Assert.False(McpToolFilters.IsReadOnly(new Tool
        {
            Name = "create_or_update_file",
            Annotations = new()
            {
                ReadOnlyHint = false
            }
        }));
        // Без пометки инструмент считается пишущим - так требует спецификация MCP
        Assert.False(McpToolFilters.IsReadOnly(new Tool
        {
            Name = "merge_pull_request"
        }));
        Assert.False(McpToolFilters.IsReadOnly(new Tool
        {
            Name = "push_files",
            Annotations = new()
            {
                DestructiveHint = true
            }
        }));
    }
}

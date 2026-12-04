using System;
using System.Collections.Generic;
using System.Linq;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace TgLlmBot.Services.Mcp.Tools;

/// <summary>
///     Отбор инструментов MCP-сервера, которые можно отдать модели.
/// </summary>
public static class McpToolFilters
{
    /// <summary>
    ///     Только инструменты, которые сервер явно пометил как читающие (<c>readOnlyHint: true</c>).
    /// </summary>
    /// <remarks>
    ///     PAT у бота один на всех и с правами только на чтение: пишущие инструменты всё равно
    ///     упадут, а их описания занимают контекст в каждом запросе. Инструмент без пометки
    ///     считается пишущим - так требует спецификация MCP.
    /// </remarks>
    public static McpClientTool[] SelectReadOnly(IEnumerable<McpClientTool> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return tools.Where(static tool => IsReadOnly(tool.ProtocolTool)).ToArray();
    }

    /// <summary>
    ///     Инструмент только читает и ничего не меняет.
    /// </summary>
    public static bool IsReadOnly(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.Annotations?.ReadOnlyHint is true;
    }
}

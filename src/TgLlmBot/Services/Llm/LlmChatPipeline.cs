using System;
using System.Collections.Generic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Tool-loop основного клиента модели: штатный <see cref="FunctionInvokingChatClient" /> из
///     Microsoft.Extensions.AI с инструментами бота и его ограничениями.
/// </summary>
/// <remarks>
///     <para>
///         Инструменты (MCP и свои) подключаются здесь, к каждому запросу, - обработчику обращений
///         знать о них незачем. Вызывает их <see cref="FunctionInvokingChatClient" /> через
///         <see cref="LlmToolInvoker" />.
///     </para>
///     <para>
///         Раундов с вызовами инструментов - не больше <see cref="MaxToolIterations" />. Следующий
///         запрос <see cref="FunctionInvokingChatClient" /> отправляет уже без инструментов, чтобы
///         модель ответила текстом.
///     </para>
/// </remarks>
public static class LlmChatPipeline
{
    /// <summary>
    ///     Сколько раундов модель может вызывать инструменты в одном запросе.
    /// </summary>
    public const int MaxToolIterations = 8;

    /// <summary>
    ///     Таймаут одного вызова инструмента (MCP-сервера или встроенного).
    /// </summary>
    public static readonly TimeSpan ToolCallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     Собирает tool-loop поверх клиента модели.
    /// </summary>
    /// <param name="modelClient">
    ///     Клиент модели. Всё, что в нём, стоит ниже <see cref="FunctionInvokingChatClient" /> и
    ///     получает каждый раунд tool-loop'а с актуальным списком сообщений.
    /// </param>
    /// <param name="tools">Инструменты для каждого запроса: список MCP-инструментов заполняется на старте.</param>
    /// <param name="loggerFactory">Фабрика логгеров.</param>
    public static IChatClient Create(IChatClient modelClient, Func<IEnumerable<AITool>> tools, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(modelClient);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        var toolInvoker = new LlmToolInvoker(ToolCallTimeout, loggerFactory.CreateLogger<LlmToolInvoker>());
        return modelClient
            .AsBuilder()
            .ConfigureOptions(options => options.Tools = [.. tools()])
            .UseFunctionInvocation(loggerFactory, functionInvocation =>
            {
                functionInvocation.MaximumIterationsPerRequest = MaxToolIterations;
                functionInvocation.FunctionInvoker = toolInvoker.InvokeAsync;
            })
            .Build();
    }
}

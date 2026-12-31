using System;
using System.Collections.Generic;
using System.Linq;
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
///         модель ответила текстом. Но о том, что инструменты кончились, модель не знает: она видит в
///         истории свои прошлые вызовы и пишет очередной. Сервер модели разбирает вызовы, только
///         когда инструменты есть в запросе (у vLLM без них <c>tool_choice</c> становится
///         <c>none</c>), поэтому такой вызов приходил обычным текстом - разметкой формата модели, у
///         Hy4 это <c>&lt;tool_calls:opensource&gt;…</c>, - и уходил в чат.
///     </para>
///     <para>
///         Теперь последний раунд уходит с <see cref="ToolsWithdrawnNotice" /> в конце последнего
///         результата инструмента - и модель отвечает текстом. А если всё же начнёт вызов, генерацию
///         на нём обрывает стоп-последовательность <see cref="ToolCallMarkupStart" />: до чата доходит
///         то, что модель успела написать до вызова.
///     </para>
/// </remarks>
public static class LlmChatPipeline
{
    /// <summary>
    ///     Сколько раундов модель может вызывать инструменты в одном запросе. В одном раунде бывает
    ///     и несколько вызовов сразу.
    /// </summary>
    public const int MaxToolIterations = 30;

    /// <summary>
    ///     Что модель узнаёт на последнем раунде tool-loop'а, когда инструментов в запросе уже нет.
    /// </summary>
    public const string ToolsWithdrawnNotice =
        "[Лимит вызовов инструментов на этот ответ исчерпан: больше их вызывать нельзя, новые вызовы не выполнятся. "
        + "Ответь пользователю сейчас обычным текстом по тому, что уже удалось узнать. "
        + "Если задачу довести до конца не вышло, так и скажи и объясни, на чём остановился.]";

    /// <summary>
    ///     Начало вызова инструмента в разметке распространённых шаблонов чата: <c>&lt;tool_call&gt;</c>
    ///     у Hermes, Qwen и GLM, <c>&lt;tool_calls:opensource&gt;</c> у Hy4.
    /// </summary>
    /// <remarks>
    ///     Стоп-последовательность только последнего раунда: там инструментов нет, и вызов в ответе
    ///     может быть только мусором. Для моделей с другой разметкой она ничего не меняет.
    /// </remarks>
    public const string ToolCallMarkupStart = "<tool_call";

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
            // Ниже FunctionInvokingChatClient: видит каждый его раунд, в том числе последний - без инструментов
            .Use(static (messages, options, next, cancellationToken) =>
            {
                var round = messages.ToList();
                return IsLastRound(round, options)
                    ? next(WithToolsWithdrawnNotice(round), WithToolCallStop(options), cancellationToken)
                    : next(round, options, cancellationToken);
            })
            .Build();
    }

    /// <summary>
    ///     Последний раунд tool-loop'а: инструментов в запросе нет, а последнее сообщение - результаты
    ///     вызовов, которые модель только что сделала.
    /// </summary>
    public static bool IsLastRound(IReadOnlyList<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return options?.Tools is not { Count: > 0 }
               && messages.Count > 0
               && messages[^1].Role == ChatRole.Tool
               && messages[^1].Contents.Any(static x => x is FunctionResultContent);
    }

    /// <summary>
    ///     Сообщения раунда с <see cref="ToolsWithdrawnNotice" /> в конце последнего результата инструмента.
    /// </summary>
    /// <remarks>
    ///     Пометка дописывается в результат инструмента, а не отдельным сообщением: системное
    ///     сообщение посреди диалога шаблоны чата части моделей отвергают, а сообщение от
    ///     пользователя выдавало бы пометку за реплику участника. Исходные сообщения не меняются:
    ///     это история <see cref="FunctionInvokingChatClient" /> и его ответ вызывающему.
    /// </remarks>
    public static IReadOnlyList<ChatMessage> WithToolsWithdrawnNotice(IReadOnlyList<ChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var round = messages.ToList();
        if (round.Count == 0)
        {
            return round;
        }

        var contents = round[^1].Contents.ToList();
        var index = contents.FindLastIndex(static x => x is FunctionResultContent);
        if (index < 0)
        {
            return round;
        }

        var result = (FunctionResultContent) contents[index];
        contents[index] = new FunctionResultContent(
            result.CallId,
            string.Concat(LlmToolInvoker.ToText(result.Result), Environment.NewLine, Environment.NewLine, ToolsWithdrawnNotice));
        var toolMessage = round[^1].Clone();
        toolMessage.Contents = contents;
        round[^1] = toolMessage;
        return round;
    }

    /// <summary>
    ///     Копия опций со стоп-последовательностью <see cref="ToolCallMarkupStart" />.
    /// </summary>
    public static ChatOptions WithToolCallStop(ChatOptions? options)
    {
        var result = options?.Clone() ?? new ChatOptions();
        result.StopSequences = [.. result.StopSequences ?? [], ToolCallMarkupStart];
        return result;
    }
}

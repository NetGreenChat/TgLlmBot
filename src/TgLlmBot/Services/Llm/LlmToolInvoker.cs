using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Вызов инструментов из tool-loop'а <see cref="FunctionInvokingChatClient" />: с таймаутом на
///     каждый вызов и с результатом в виде текста, который модель увидит как есть.
/// </summary>
/// <remarks>
///     <para>
///         Сами вызовы логирует <see cref="FunctionInvokingChatClient" /> на уровне Debug (уровень его
///         категории задан в appsettings.json).
///     </para>
///     <para>
///         Ответ MCP-сервера ничем не ограничен по времени: в эксперименте вызов висел больше трёх
///         минут, и весь чат всё это время ждал. Вызов, не уложившийся в таймаут, отменяется, а
///         модель получает понятный текст об этом вместо безликого "Error: Function failed." - и
///         может ответить без инструмента.
///     </para>
///     <para>
///         Коннектор OpenAI пишет в запрос строковый результат как есть, а любой другой сериализует
///         в JSON: текстовый ответ MCP-клиента (<see cref="TextContent" />) ушёл бы модели в виде
///         <c>{"$type":"text","text":"…"}</c>, с текстом, экранированным дважды, а кириллица в JSON
///         превратилась бы в <c>\uXXXX</c>. Поэтому результат всегда превращается в строку здесь.
///     </para>
///     <para>
///         Длина результата ограничена: файл из GitHub или выдача поиска бывают на мегабайты, а
///         тело запроса к модели пересобирается на каждом раунде tool-loop'а вместе с вложениями и
///         обязано влезть в лимит сервера модели (см. <c>EmbeddedMediaBudget</c>). Длинный
///         результат обрезается, и модель видит в конце явную пометку об этом.
///     </para>
/// </remarks>
public sealed partial class LlmToolInvoker
{
    /// <summary>
    ///     Сколько символов результата инструмента модель видит по умолчанию: это порядка 25-30
    ///     тысяч токенов и пара сотен килобайт тела запроса - десятки таких результатов влезают в
    ///     запас, который бюджет вложений оставляет под tool-loop.
    /// </summary>
    public const int DefaultMaxResultChars = 100_000;

    /// <summary>
    ///     JSON одной строкой и без экранирования кириллицы: так модель тратит на результат меньше
    ///     токенов, чем на JSON с отступами по умолчанию <see cref="AIJsonUtilities.DefaultOptions" />.
    /// </summary>
    private static readonly JsonTypeInfo<object> CompactJson = CreateCompactJson();

    private readonly ILogger<LlmToolInvoker> _logger;
    private readonly int _maxResultChars;
    private readonly TimeSpan _timeout;

    public LlmToolInvoker(TimeSpan timeout, ILogger<LlmToolInvoker> logger)
        : this(timeout, DefaultMaxResultChars, logger)
    {
    }

    /// <param name="timeout">Таймаут одного вызова инструмента.</param>
    /// <param name="maxResultChars">Сколько символов результата показывать модели - остальное обрезается.</param>
    /// <param name="logger">Логгер.</param>
    public LlmToolInvoker(TimeSpan timeout, int maxResultChars, ILogger<LlmToolInvoker> logger)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxResultChars, 1);
        ArgumentNullException.ThrowIfNull(logger);
        _timeout = timeout;
        _maxResultChars = maxResultChars;
        _logger = logger;
    }

    /// <summary>
    ///     Делегат для <see cref="FunctionInvokingChatClient.FunctionInvoker" />.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public async ValueTask<object?> InvokeAsync(FunctionInvocationContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var name = context.Function.Name;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            var result = await context.Function.InvokeAsync(context.Arguments, timeout.Token);
            return Truncate(name, ToText(result));
        }
        catch (Exception ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Отменили мы сами по таймауту: модели - внятное объяснение, в лог - предупреждение
            Log.ToolTimedOut(_logger, ex, name, (long) _timeout.TotalSeconds);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Ошибка: инструмент {name} не ответил за {(long) _timeout.TotalSeconds} с, результата нет. Не вызывай его повторно в этом ответе.");
        }
    }

    /// <summary>
    ///     Результат инструмента в том виде, в каком его увидит модель: текст - как есть, несколько
    ///     текстовых блоков ответа MCP-сервера - одним текстом, остальное - компактным JSON.
    /// </summary>
    /// <returns>
    ///     Текст результата или <see langword="null" />, если инструмент ничего не вернул: тогда
    ///     <see cref="FunctionInvokingChatClient" /> подставит своё "Success: Function completed.".
    /// </returns>
    public static string? ToText(object? result)
    {
        return result switch
        {
            null => null,
            string text => text,
            TextContent text => text.Text,
            IReadOnlyCollection<AIContent> contents when contents.Count > 0 && contents.All(static x => x is TextContent) =>
                string.Join(Environment.NewLine, contents.Cast<TextContent>().Select(static x => x.Text)),
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => JsonSerializer.Serialize(result, CompactJson)
        };
    }

    private static JsonTypeInfo<object> CreateCompactJson()
    {
        var options = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false
        };
        options.MakeReadOnly();
        return options.GetTypeInfo<object>();
    }

    /// <summary>
    ///     Результат целиком - или его начало с пометкой об обрезке, если он длиннее
    ///     <see cref="_maxResultChars" /> символов.
    /// </summary>
    private string? Truncate(string toolName, string? text)
    {
        if (text is null || text.Length <= _maxResultChars)
        {
            return text;
        }

        Log.ToolResultTruncated(_logger, toolName, text.Length, _maxResultChars);
        var kept = _maxResultChars;
        // Не резать суррогатную пару пополам: половинка эмодзи - невалидный UTF-16
        if (char.IsHighSurrogate(text[kept - 1]))
        {
            kept--;
        }

        var note = string.Create(
            CultureInfo.InvariantCulture,
            $"[Результат инструмента обрезан: он слишком длинный, показаны первые {kept} из {text.Length} символов. Что было дальше, ты не видел - не выдумывай это.]");
        return string.Concat(text.AsSpan(0, kept), Environment.NewLine, Environment.NewLine, note);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tool {ToolName} did not respond within {TimeoutSeconds} s and was cancelled")]
        public static partial void ToolTimedOut(ILogger logger, Exception exception, string toolName, long timeoutSeconds);

        [LoggerMessage(Level = LogLevel.Information, Message = "Result of tool {ToolName} is {ResultChars} chars long, the model sees only the first {MaxChars}")]
        public static partial void ToolResultTruncated(ILogger logger, string toolName, int resultChars, int maxChars);
    }
}

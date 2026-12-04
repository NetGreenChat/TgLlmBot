using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Вызов инструментов из tool-loop'а <see cref="FunctionInvokingChatClient" />: с таймаутом на
///     каждый вызов, записью в лог и приведением результата к тексту.
/// </summary>
/// <remarks>
///     <para>
///         Ответ MCP-сервера ничем не ограничен по времени: в эксперименте вызов висел больше трёх
///         минут, и весь чат всё это время ждал. Вызов, не уложившийся в таймаут, отменяется, а
///         модель получает понятный текст об этом вместо безликого "Error: Function failed." - и
///         может ответить без инструмента.
///     </para>
///     <para>
///         MCP-клиент отдаёт текстовый результат объектом <see cref="TextContent" />, и коннектор
///         OpenAI сериализовал бы его JSON-ом вида <c>{"$type":"text","text":"…"}</c>: текст -
///         а это чаще всего тоже JSON - экранировался бы дважды и съедал лишние токены. Поэтому
///         текстовый результат превращается в обычную строку, а JSON - в компактную строку, до
///         любой сериализации: одинаково и для запросов с вложениями, и без.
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

    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        // Кириллицу не экранируем - так же, как её пишет в тело запроса OpenAI SDK
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false
    };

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
        Log.ToolInvoking(_logger, name, context.Iteration + 1);
        var started = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            var result = await context.Function.InvokeAsync(context.Arguments, timeout.Token);
            var elapsedMs = (long) Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Log.ToolInvoked(_logger, name, elapsedMs);
            return LimitResult(name, NormalizeResult(result));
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
    ///     Результат инструмента в том виде, в каком его стоит показывать модели: текст - строкой,
    ///     JSON - компактной строкой, остальное (картинки и т.п.) - как есть, на усмотрение коннектора.
    /// </summary>
    public static object? NormalizeResult(object? result)
    {
        switch (result)
        {
            case null:
            case string:
                return result;
            case TextContent text:
                return text.Text;
            case IEnumerable<AIContent> contents:
                return JoinTexts(contents) ?? result;
            case JsonElement { ValueKind: JsonValueKind.String } element:
                return element.GetString();
            case JsonElement { ValueKind: JsonValueKind.Object or JsonValueKind.Array } element:
                return ToCompactJson(element);
            default:
                return result;
        }
    }

    /// <summary>
    ///     Результат, который модель увидит целиком, - или его начало с пометкой об обрезке, если он
    ///     длиннее <see cref="_maxResultChars" /> символов.
    /// </summary>
    /// <remarks>
    ///     Нетекстовый результат (например, двоичный файл, приложенный к ответу MCP-сервера) коннектор
    ///     запишет в запрос JSON-ом - его длина и считается. Если он длиннее предела, модель получает
    ///     обрезанный текст этого JSON вместо объекта.
    /// </remarks>
    private object? LimitResult(string toolName, object? result)
    {
        var text = result as string ?? SerializeLikeConnector(result);
        if (text is null || text.Length <= _maxResultChars)
        {
            return result;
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

    /// <summary>
    ///     Нетекстовый результат так, как его запишет в запрос коннектор OpenAI, или
    ///     <see langword="null" />, если сериализовать его нельзя (тогда коннектор отправит пустую строку).
    /// </summary>
    private static string? SerializeLikeConnector(object? result)
    {
        if (result is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions.GetTypeInfo<object>());
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Несколько текстовых блоков ответа MCP-сервера - одним текстом, или <see langword="null" />,
    ///     если среди блоков есть не только текст.
    /// </summary>
    private static string? JoinTexts(IEnumerable<AIContent> contents)
    {
        var items = contents as IReadOnlyCollection<AIContent> ?? contents.ToArray();
        return items.Count > 0 && items.All(static x => x is TextContent)
            ? string.Join(Environment.NewLine, items.Cast<TextContent>().Select(static x => x.Text))
            : null;
    }

    /// <summary>
    ///     JSON одной строкой, без отступов: результат функции, собранной через
    ///     <see cref="AIFunctionFactory" />, хранится с отступами, а модели они ни к чему.
    /// </summary>
    private static string ToCompactJson(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, CompactWriterOptions))
        {
            element.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Invoking tool {ToolName} (tool-loop iteration {Iteration})")]
        public static partial void ToolInvoking(ILogger logger, string toolName, int iteration);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tool {ToolName} completed in {ElapsedMs} ms")]
        public static partial void ToolInvoked(ILogger logger, string toolName, long elapsedMs);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tool {ToolName} did not respond within {TimeoutSeconds} s and was cancelled")]
        public static partial void ToolTimedOut(ILogger logger, Exception exception, string toolName, long timeoutSeconds);

        [LoggerMessage(Level = LogLevel.Information, Message = "Result of tool {ToolName} is {ResultChars} chars long, the model sees only the first {MaxChars}")]
        public static partial void ToolResultTruncated(ILogger logger, string toolName, int resultChars, int maxChars);
    }
}

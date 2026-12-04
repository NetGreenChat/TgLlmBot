using System;
using System.ClientModel.Primitives;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Политика повторов запросов к LLM: не больше заданного числа повторов, с ощутимой паузой
///     перед повтором и без повторов на таймаут.
/// </summary>
/// <remarks>
///     <para>
///         Без явной политики клиент берёт <see cref="ClientRetryPolicy.Default" />: три повтора, и
///         в System.ClientModel 1.16 у этого экземпляра нулевая начальная задержка (статическое поле
///         с задержкой инициализируется уже после него). Ответ 500 повторялся четыре раза за
///         миллисекунды - с тем же телом до десятков мегабайт, а зависший сервер держал чат
///         четыре таймаута подряд.
///     </para>
///     <para>
///         Таймаут не повторяется: если сервер не ответил за отведённое время, второй такой же
///         запрос почти наверняка повиснет так же, а чат всё это время ждёт. Ошибки соединения
///         и 5xx (сервер модели перезапускается) повторяются после паузы.
///     </para>
/// </remarks>
public sealed class LlmRetryPolicy : ClientRetryPolicy
{
    /// <summary>
    ///     Потолок паузы, даже если сервер в Retry-After попросил подождать дольше.
    /// </summary>
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _retryDelay;

    /// <param name="maxRetries">Сколько раз повторять запрос после неудачной попытки.</param>
    /// <param name="retryDelay">Пауза перед повтором - не меньше её, даже если сервер не просил ждать.</param>
    /// <param name="loggerFactory">Фабрика логгеров для записей о повторах.</param>
    public LlmRetryPolicy(int maxRetries, TimeSpan retryDelay, ILoggerFactory? loggerFactory)
        : base(maxRetries, true, loggerFactory)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);
        _retryDelay = retryDelay;
    }

    protected override bool ShouldRetry(PipelineMessage message, Exception? exception)
    {
        ArgumentNullException.ThrowIfNull(message);
        // Отмена вызывающим или истёкший NetworkTimeout (и таймаут HttpClient) - всегда
        // OperationCanceledException: такое не повторяем
        if (exception is OperationCanceledException)
        {
            return false;
        }

        // 408 - тот же таймаут, только на стороне сервера
        if (exception is null && message.Response?.Status == 408)
        {
            return false;
        }

        return base.ShouldRetry(message, exception);
    }

    protected override TimeSpan GetNextDelay(PipelineMessage message, int tryCount)
    {
        var suggested = base.GetNextDelay(message, tryCount);
        if (suggested < _retryDelay)
        {
            return _retryDelay;
        }

        return suggested > MaxRetryDelay ? MaxRetryDelay : suggested;
    }
}

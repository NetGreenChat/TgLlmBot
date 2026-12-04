using System;
using System.Diagnostics.CodeAnalysis;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Исход одного шага конвейера вложений (скачивания, отрисовки, подготовки к показу модели):
///     результат либо неудача с пометкой, есть ли смысл повторить попытку позже.
/// </summary>
/// <remarks>
///     От пометки зависит судьба вложения в фоновом распознавании: временный сбой (сеть, сбой
///     Telegram, занятый рендерер) оставляет вложение недоделанным, и его подберёт следующий
///     проход подчистки, а постоянный (битый или неподдерживаемый файл) повтором не лечится.
/// </remarks>
/// <typeparam name="T">Тип результата.</typeparam>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types")]
public sealed class MediaOperationResult<T>
    where T : class
{
    private static readonly MediaOperationResult<T> Transient = new(null, true);

    private static readonly MediaOperationResult<T> Permanent = new(null, false);

    private MediaOperationResult(T? value, bool isTransientFailure)
    {
        Value = value;
        IsFailed = value is null;
        IsTransientFailure = isTransientFailure;
    }

    /// <summary>
    ///     Шаг не удался.
    /// </summary>
    [MemberNotNullWhen(false, nameof(Value))]
    public bool IsFailed { get; }

    /// <summary>
    ///     Результат удачного шага.
    /// </summary>
    public T? Value { get; }

    /// <summary>
    ///     Неудача временная: повтор попытки позже может пройти.
    /// </summary>
    public bool IsTransientFailure { get; }

    public static MediaOperationResult<T> Success(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(value, false);
    }

    /// <summary>
    ///     Неудача, которую стоит повторить позже: сеть, сбой Telegram, перезапуск сервера, занятость.
    /// </summary>
    public static MediaOperationResult<T> TransientFailure()
    {
        return Transient;
    }

    /// <summary>
    ///     Неудача, которую повтор не исправит: файл битый, неподдерживаемый или слишком большой.
    /// </summary>
    public static MediaOperationResult<T> PermanentFailure()
    {
        return Permanent;
    }

    public static MediaOperationResult<T> Failure(bool isTransient)
    {
        return isTransient ? Transient : Permanent;
    }
}

using System;
using System.Diagnostics.CodeAnalysis;

namespace TgLlmBot.Services.Llm.Descriptions;

/// <summary>
///     Итог попытки описать вложение: описание (полное или оборванное) либо неудача с пометкой,
///     стоит ли её повторять.
/// </summary>
public sealed class MediaDescriptionResult
{
    private static readonly MediaDescriptionResult Transient = new(MediaDescriptionStatus.TransientFailure, null);

    private static readonly MediaDescriptionResult Permanent = new(MediaDescriptionStatus.PermanentFailure, null);

    private MediaDescriptionResult(MediaDescriptionStatus status, string? description)
    {
        Status = status;
        Description = description;
    }

    public MediaDescriptionStatus Status { get; }

    /// <summary>
    ///     Описание, если модель его вернула.
    /// </summary>
    public string? Description { get; }

    /// <summary>
    ///     Модель вернула описание - полное или оборванное лимитом токенов.
    /// </summary>
    [MemberNotNullWhen(true, nameof(Description))]
    public bool HasDescription => Description is not null;

    public static MediaDescriptionResult Described(string description)
    {
        ArgumentException.ThrowIfNullOrEmpty(description);
        return new(MediaDescriptionStatus.Described, description);
    }

    public static MediaDescriptionResult Truncated(string description)
    {
        ArgumentException.ThrowIfNullOrEmpty(description);
        return new(MediaDescriptionStatus.Truncated, description);
    }

    public static MediaDescriptionResult TransientFailure()
    {
        return Transient;
    }

    public static MediaDescriptionResult PermanentFailure()
    {
        return Permanent;
    }
}

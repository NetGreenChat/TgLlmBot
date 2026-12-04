using System;
using System.ComponentModel.DataAnnotations;

namespace TgLlmBot.Configuration.Options.Validation;

/// <summary>
///     Значение не должно быть плейсхолдером из примера настроек (<see cref="ConfigurationPlaceholders" />).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NotPlaceholderAttribute : ValidationAttribute
{
    public NotPlaceholderAttribute()
        : base("The {0} field still holds a placeholder from the sample settings. Set a real value (e.g. via User Secrets or environment variables).")
    {
    }

    public override bool IsValid(object? value)
    {
        return value is not string text || !ConfigurationPlaceholders.IsPlaceholder(text);
    }
}

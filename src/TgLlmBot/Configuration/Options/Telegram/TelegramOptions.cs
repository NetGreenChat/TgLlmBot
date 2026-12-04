using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using TgLlmBot.Configuration.Options.Validation;

namespace TgLlmBot.Configuration.Options.Telegram;

[SuppressMessage("ReSharper", "PreferConcreteValueOverDefault")]
public class TelegramOptions
{
    [Required]
    [MaxLength(10000)]
    [NotPlaceholder]
    public string BotToken { get; set; } = default!;

    [Required]
    [MinLength(1)]
    public long[] AllowedChatIds { get; set; } = default!;

    [Required]
    [MinLength(1)]
    [MaxLength(100)]
    public string BotName { get; set; } = default!;
}

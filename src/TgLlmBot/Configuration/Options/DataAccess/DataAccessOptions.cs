using System.ComponentModel.DataAnnotations;
using TgLlmBot.Configuration.Options.Validation;

namespace TgLlmBot.Configuration.Options.DataAccess;

public class DataAccessOptions
{
    [Required]
    [MaxLength(1000)]
    [NotPlaceholder]
    public string PostgresConnectionString { get; set; } = default!;
}

using System.ComponentModel.DataAnnotations;

namespace TgLlmBot.Configuration.Options.Mcp;

public class McpGithubOptions
{
    public bool Enabled { get; set; } = true;

    [Required]
    [MaxLength(2000)]
    public string Endpoint { get; set; } = "https://api.githubcopilot.com/mcp/";

    [MaxLength(500)]
    public string? PersonalAccessToken { get; set; }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TgLlmBot.Configuration.Options;
using TgLlmBot.Configuration.Options.Validation;
using TgLlmBot.Configuration.TypedConfiguration;
using TgLlmBot.Extensions.Configuration;

namespace TgLlmBot.Tests.Telegram;

public class ConfigurationTests
{
    private static readonly Dictionary<string, string?> ValidSettings = new()
    {
        ["Telegram:BotToken"] = "123456:REAL-TOKEN",
        ["Telegram:AllowedChatIds:0"] = "-1001",
        ["Telegram:BotName"] = "Альфа",
        ["Llm:Endpoint"] = "http://localhost:1234/v1",
        ["Llm:ApiKey"] = "sk-real",
        ["Llm:Model"] = "default",
        ["Llm:DefaultResponse"] = "Не удалось получить ответ от LLM",
        ["DataAccess:PostgresConnectionString"] = "Host=localhost;Port=5432;Database=tgbot;Username=postgres;Password=postgres;"
    };

    [Fact]
    public void WithoutMcpSection_BotRunsWithoutMcp()
    {
        var config = Convert(ValidSettings);

        Assert.Null(config.Mcp.Github);
        Assert.Null(config.Mcp.Exa);
        Assert.False(config.Llm.IsPaid);
    }

    [Fact]
    public void IsPaid_IsReadFromLlmSection()
    {
        var config = Convert(With(("Llm:IsPaid", "true")));

        Assert.True(config.Llm.IsPaid);
    }

    [Theory]
    [InlineData("Telegram:BotToken", "<BOT_TOKEN_HERE>")]
    [InlineData("Llm:ApiKey", "<LLM_API_KEY_HERE>")]
    [InlineData("Llm:ApiKey", "  <LLM_API_KEY_HERE>  ")]
    [InlineData("DataAccess:PostgresConnectionString", "<CONNECTION_STRING>")]
    public void Placeholder_IsRejected(string key, string value)
    {
        var error = Assert.Throws<OptionsValidationException>(() => Convert(With((key, value))));

        Assert.Contains("placeholder", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Mcp:Github", "PersonalAccessToken", "<YOUR_GITHUB_PAT>")]
    [InlineData("Mcp:Exa", "ApiKey", "<YOUR_EXA_API_KEY>")]
    public void EnabledMcpWithPlaceholder_IsRejected(string section, string key, string value)
    {
        var error = Assert.Throws<ArgumentException>(() => Convert(With(($"{section}:Enabled", "true"), ($"{section}:{key}", value))));

        Assert.Contains("placeholder", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DisabledMcpWithPlaceholder_IsAllowed()
    {
        var config = Convert(With(
            ("Mcp:Github:Enabled", "false"),
            ("Mcp:Github:PersonalAccessToken", "<YOUR_GITHUB_PAT>"),
            ("Mcp:Exa:Enabled", "false"),
            ("Mcp:Exa:ApiKey", "<YOUR_EXA_API_KEY>")));

        Assert.Null(config.Mcp.Github);
        Assert.Null(config.Mcp.Exa);
    }

    [Fact]
    public void WithoutToolsSection_HardwareInfoIsOff()
    {
        var config = Convert(ValidSettings);

        Assert.Null(config.Tools.BotHardware);
        Assert.Null(config.Tools.InferenceHardware);
    }

    [Fact]
    public void EnabledHardwareInfo_KeepsItsOwnDescription()
    {
        var both = Convert(With(
            ("Tools:BotHardware:Enabled", "true"),
            ("Tools:BotHardware:Description", "  Мини-ПК, 16 ГБ DDR4 "),
            ("Tools:InferenceHardware:Enabled", "true"),
            ("Tools:InferenceHardware:Description", "Сервер с двумя видеокартами")));
        // Описание осталось в настройках, но сам инструмент выключен
        var onlyBot = Convert(With(
            ("Tools:BotHardware:Enabled", "true"),
            ("Tools:BotHardware:Description", "Мини-ПК"),
            ("Tools:InferenceHardware:Enabled", "false"),
            ("Tools:InferenceHardware:Description", "Сервер с двумя видеокартами")));

        Assert.Equal("Мини-ПК, 16 ГБ DDR4", both.Tools.BotHardware?.Description);
        Assert.Equal("Сервер с двумя видеокартами", both.Tools.InferenceHardware?.Description);
        Assert.Equal("Мини-ПК", onlyBot.Tools.BotHardware?.Description);
        Assert.Null(onlyBot.Tools.InferenceHardware);
    }

    [Theory]
    [InlineData("Tools:BotHardware", null)]
    [InlineData("Tools:BotHardware", "   ")]
    [InlineData("Tools:InferenceHardware", "")]
    [InlineData("Tools:InferenceHardware", "<INFERENCE_HARDWARE_DESCRIPTION>")]
    public void EnabledHardwareInfoWithoutDescription_IsRejected(string section, string? description)
    {
        var error = Assert.Throws<ArgumentException>(() => Convert(With(($"{section}:Enabled", "true"), ($"{section}:Description", description))));

        // Из сообщения понятно, какую настройку заполнить
        Assert.Contains($"{section}:Description", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<YOUR_GITHUB_PAT>", true)]
    [InlineData(" <x> ", true)]
    [InlineData("ghp_realtoken", false)]
    [InlineData("<>", false)]
    [InlineData("a<b>", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPlaceholder(string? value, bool expected)
    {
        Assert.Equal(expected, ConfigurationPlaceholders.IsPlaceholder(value));
    }

    [Fact]
    public void SampleSettings_PointAtVersionedEndpoint_AndOnlyPlaceholdersNeedValues()
    {
        var sample = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", false)
            .Build();

        Assert.EndsWith("/v1", sample["Llm:Endpoint"], StringComparison.Ordinal);
        Assert.Equal("false", sample["Llm:IsPaid"], StringComparer.OrdinalIgnoreCase);
        // Образец с заполненными секретами и списком чатов проходит валидацию
        var filled = new ConfigurationBuilder()
            .AddConfiguration(sample)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telegram:BotToken"] = "123456:REAL-TOKEN",
                ["Telegram:AllowedChatIds:0"] = "-1001",
                ["Llm:ApiKey"] = "sk-real",
                ["Mcp:Github:PersonalAccessToken"] = "github_pat_real",
                ["Mcp:Exa:ApiKey"] = "exa-real"
            })
            .Build();
        var config = filled.GetTypedConfigurationFromOptions<ApplicationOptions, ApplicationConfiguration>(ApplicationConfiguration.Convert);
        Assert.NotNull(config.Mcp.Github);
        Assert.NotNull(config.Mcp.Exa);
        // Описание железа у каждого своё: пока его не заполнили, инструменты выключены
        Assert.Null(config.Tools.BotHardware);
        Assert.Null(config.Tools.InferenceHardware);
    }

    [Fact]
    public void SecretsInsertedBeforeEnvironment_RankAboveFilesAndBelowEnvironmentAndCommandLine()
    {
        var section = "Precedence" + Guid.NewGuid().ToString("N");
        var contentRoot = Directory.CreateTempSubdirectory("tgllmbot-config-");
        try
        {
            File.WriteAllText(
                Path.Combine(contentRoot.FullName, "appsettings.json"),
                $$$"""{"{{{section}}}":{"FromFile":"file","FromSecrets":"file","FromEnv":"file","FromCli":"file"}}""");
            Environment.SetEnvironmentVariable($"{section}__FromEnv", "env");
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = [$"--{section}:FromCli=cli"],
                EnvironmentName = Environments.Production,
                ContentRootPath = contentRoot.FullName
            });

            builder.Configuration.InsertBeforeEnvironment([
                new MemoryConfigurationSource
                {
                    InitialData = new Dictionary<string, string?>
                    {
                        [$"{section}:FromSecrets"] = "secrets",
                        [$"{section}:FromEnv"] = "secrets",
                        [$"{section}:FromCli"] = "secrets"
                    }
                }
            ]);

            Assert.Equal("file", builder.Configuration[$"{section}:FromFile"]);
            Assert.Equal("secrets", builder.Configuration[$"{section}:FromSecrets"]);
            Assert.Equal("env", builder.Configuration[$"{section}:FromEnv"]);
            Assert.Equal("cli", builder.Configuration[$"{section}:FromCli"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable($"{section}__FromEnv", null);
            contentRoot.Delete(true);
        }
    }

    [Fact]
    public void AddUserSecretsBeforeEnvironment_WithoutSecretsId_ChangesNothing()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddEnvironmentVariables();
        var before = configuration.Sources.Count;

        configuration.AddUserSecretsBeforeEnvironment(typeof(ConfigurationTests).Assembly);

        Assert.Equal(before, configuration.Sources.Count);
    }

    private static Dictionary<string, string?> With(params (string Key, string? Value)[] overrides)
    {
        var settings = new Dictionary<string, string?>(ValidSettings);
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        return settings;
    }

    private static ApplicationConfiguration Convert(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return configuration.GetTypedConfigurationFromOptions<ApplicationOptions, ApplicationConfiguration>(ApplicationConfiguration.Convert);
    }
}

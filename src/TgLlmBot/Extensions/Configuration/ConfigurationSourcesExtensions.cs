using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace TgLlmBot.Extensions.Configuration;

public static class ConfigurationSourcesExtensions
{
    /// <summary>
    ///     Подключает user secrets так, чтобы их перебивали переменные окружения и командная строка.
    /// </summary>
    /// <remarks>
    ///     В Development секреты подключает сам <c>Host.CreateApplicationBuilder</c> - сразу за
    ///     <c>appsettings.{Environment}.json</c>, раньше переменных окружения и командной строки.
    ///     В остальных окружениях их нужно подключить так же. Добавленные в конец цепочки, они
    ///     перебивали и <c>Telegram__BotToken</c>, и <c>--Telegram:BotToken</c>: «тестовая» копия бота
    ///     с прод-токеном в секретах поднималась на проде.
    /// </remarks>
    public static IConfigurationBuilder AddUserSecretsBeforeEnvironment(this IConfigurationBuilder configuration, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(assembly);
        var secrets = new ConfigurationBuilder()
            .AddUserSecrets(assembly, true)
            .Sources;
        return configuration.InsertBeforeEnvironment(secrets);
    }

    /// <summary>
    ///     Вставляет источники настроек сразу перед переменными окружения и командной строкой
    ///     приложения, то есть с приоритетом выше файлов настроек, но ниже env и CLI.
    /// </summary>
    /// <remarks>
    ///     Переменные окружения <c>DOTNET_*</c> и аргументы командной строки, которые хост читает для
    ///     себя, стоят раньше файлов настроек, поэтому место ищется после последнего файла. Если env и
    ///     CLI в цепочке нет, источники добавляются в конец.
    /// </remarks>
    public static IConfigurationBuilder InsertBeforeEnvironment(this IConfigurationBuilder configuration, IEnumerable<IConfigurationSource> sources)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(sources);
        var chain = configuration.Sources;
        var index = FindApplicationEnvironmentIndex(chain);
        foreach (var source in sources)
        {
            chain.Insert(index, source);
            index++;
        }

        return configuration;
    }

    private static int FindApplicationEnvironmentIndex(IList<IConfigurationSource> chain)
    {
        var lastFile = -1;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            if (chain[i] is FileConfigurationSource)
            {
                lastFile = i;
                break;
            }
        }

        for (var i = lastFile + 1; i < chain.Count; i++)
        {
            if (chain[i] is EnvironmentVariablesConfigurationSource or CommandLineConfigurationSource)
            {
                return i;
            }
        }

        return chain.Count;
    }
}

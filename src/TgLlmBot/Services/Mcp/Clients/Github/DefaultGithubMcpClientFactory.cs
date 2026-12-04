using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using TgLlmBot.Services.Mcp.Enums;

namespace TgLlmBot.Services.Mcp.Clients.Github;

public class DefaultGithubMcpClientFactory : IGithubMcpClientFactory
{
    public const string GithubHttpClientName = $"http-client-factory-{nameof(McpClientName.Github)}";

    /// <summary>
    ///     Заголовок удалённого GitHub MCP-сервера: с ним сервер отдаёт только читающие инструменты.
    /// </summary>
    /// <remarks>
    ///     PAT у бота один на всех и только на чтение: пишущие инструменты всё равно бы падали,
    ///     а их описания занимали бы контекст. Сервер, который заголовок не знает (например,
    ///     локальный), отфильтрует уже сам бот - по пометке <c>readOnlyHint</c> инструмента.
    /// </remarks>
    private const string ReadOnlyHeaderName = "X-MCP-Readonly";
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILoggerFactory _loggerFactory;

    private readonly DefaultGithubMcpClientFactoryOptions _options;

    public DefaultGithubMcpClientFactory(
        DefaultGithubMcpClientFactoryOptions options,
        ILoggerFactory loggerFactory,
        IHttpClientFactory httpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _options = options;
        _loggerFactory = loggerFactory;
        _httpClientFactory = httpClientFactory;
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope")]
    public async Task<McpClient> CreateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var httpClient = _httpClientFactory.CreateClient(GithubHttpClientName);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = _options.Endpoint,
                Name = nameof(McpClientName.Github),
                AdditionalHeaders = new Dictionary<string, string>
                {
                    { "Authorization", $"Bearer {_options.GithubPat}" },
                    { ReadOnlyHeaderName, "true" }
                }
            },
            httpClient,
            _loggerFactory,
            ownsHttpClient: false);
        return await McpClient.CreateAsync(
            transport,
            null,
            _loggerFactory,
            cancellationToken);
    }
}

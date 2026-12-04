using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using TgLlmBot.Services.OpenRouter.Models;

namespace TgLlmBot.Services.OpenRouter;

/// <summary>
///     Статистика ключа у того же сервера, что и LLM.
/// </summary>
/// <remarks>
///     <para>
///         Раньше ключ основной LLM уходил на зашитый <c>https://openrouter.ai</c> при любом эндпоинте -
///         в том числе ключ локальной модели или другого провайдера. Теперь адрес строится из
///         <c>Llm:Endpoint</c>, а редиректы HTTP-клиенту запрещены при регистрации, чтобы заголовок
///         с ключом не уехал на чужой хост и по ответу сервера.
///     </para>
///     <para>
///         Удачный ответ кэшируется на несколько секунд. Обновление идёт под блокировкой: одновременные
///         команды не шлют запросы параллельно, а получают результат того, кто успел первым.
///     </para>
/// </remarks>
public sealed class DefaultOpenRouterKeyUsageProvider : IOpenRouterKeyUsageProvider, IDisposable
{
    /// <summary>
    ///     Имя HTTP-клиента в <see cref="IHttpClientFactory" />.
    /// </summary>
    public const string HttpClientName = "llm-key-usage";

    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly DefaultOpenRouterKeyUsageProviderOptions _options;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private CachedStats? _cached;

    public DefaultOpenRouterKeyUsageProvider(
        IHttpClientFactory httpClientFactory,
        DefaultOpenRouterKeyUsageProviderOptions options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _httpClientFactory = httpClientFactory;
        _options = options;
        _timeProvider = timeProvider;
    }

    public void Dispose()
    {
        _refreshLock.Dispose();
    }

    public async Task<OpenRouterStats> GetOpenRouterKeyUsageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TryGetFresh(out var stats))
        {
            return stats;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Пока ждали блокировку, статистику мог обновить соседний запрос
            if (TryGetFresh(out stats))
            {
                return stats;
            }

            stats = await RequestAsync(cancellationToken);
            Volatile.Write(ref _cached, new(stats, _timeProvider.GetUtcNow()));
            return stats;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private bool TryGetFresh([NotNullWhen(true)] out OpenRouterStats? stats)
    {
        var cached = Volatile.Read(ref _cached);
        if (cached is not null && _timeProvider.GetUtcNow() - cached.ReceivedAt < CacheDuration)
        {
            stats = cached.Stats;
            return true;
        }

        stats = null;
        return false;
    }

    private async Task<OpenRouterStats> RequestAsync(CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(_options.RequestTimeout, _timeProvider);
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var httpClient = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, _options.KeyInfoUri);
        request.Headers.Authorization = new("Bearer", _options.ApiKey);
        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestCancellation.Token);
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadFromJsonAsync<KeyInfoResponse>(requestCancellation.Token);
            if (content?.Data is not { } data)
            {
                throw new InvalidOperationException("The key info response has no 'data' object.");
            }

            return new(data.Usage ?? 0m, data.LimitRemaining, data.Limit);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(string.Create(
                CultureInfo.InvariantCulture,
                $"The key info request timed out after {_options.RequestTimeout.TotalSeconds:0.#} s."));
        }
    }

    private sealed record CachedStats(OpenRouterStats Stats, DateTimeOffset ReceivedAt);

    private sealed class KeyInfoResponse
    {
        [JsonPropertyName("data")]
        public KeyInfoData? Data { get; set; }
    }

    private sealed class KeyInfoData
    {
        /// <summary>
        ///     Лимит ключа; у ключа без лимита - <c>null</c>.
        /// </summary>
        [JsonPropertyName("limit")]
        public decimal? Limit { get; set; }

        /// <summary>
        ///     Остаток лимита; у ключа без лимита - <c>null</c>.
        /// </summary>
        [JsonPropertyName("limit_remaining")]
        public decimal? LimitRemaining { get; set; }

        [JsonPropertyName("usage")]
        public decimal? Usage { get; set; }
    }
}

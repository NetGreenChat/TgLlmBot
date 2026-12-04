using System;

namespace TgLlmBot.Services.OpenRouter;

public class DefaultOpenRouterKeyUsageProviderOptions
{
    /// <summary>
    ///     Сколько ждать ответа по умолчанию. Команда выполняется прямо в цикле приёма апдейтов,
    ///     поэтому ждать долго нельзя: пока она висит, бот не отвечает ни в одном чате.
    /// </summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);

    public DefaultOpenRouterKeyUsageProviderOptions(Uri llmEndpoint, string apiKey, TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(llmEndpoint);
        if (!llmEndpoint.IsAbsoluteUri)
        {
            throw new ArgumentException("LLM endpoint must be an absolute URI.", nameof(llmEndpoint));
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(apiKey));
        }

        var timeout = requestTimeout ?? DefaultRequestTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        KeyInfoUri = BuildKeyInfoUri(llmEndpoint);
        ApiKey = apiKey;
        RequestTimeout = timeout;
    }

    /// <summary>
    ///     Адрес статистики ключа: <c>{Llm:Endpoint}/key</c> - тот же хост, что у самой LLM,
    ///     так что ключ не уходит никуда, кроме сервера, которому он выдан.
    /// </summary>
    public Uri KeyInfoUri { get; }

    /// <summary>
    ///     Ключ LLM.
    /// </summary>
    public string ApiKey { get; }

    /// <summary>
    ///     Сколько ждать ответа.
    /// </summary>
    public TimeSpan RequestTimeout { get; }

    private static Uri BuildKeyInfoUri(Uri llmEndpoint)
    {
        var builder = new UriBuilder(llmEndpoint);
        builder.Path = builder.Path.TrimEnd('/') + "/key";
        return builder.Uri;
    }
}

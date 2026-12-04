using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using OpenAI;

namespace TgLlmBot.Tests.Llm.Fakes;

/// <summary>
///     Сервер OpenAI-совместимого API в памяти: запоминает тела запросов и отвечает заготовками.
/// </summary>
internal sealed class FakeLlmServer : HttpMessageHandler
{
    public const string Model = "test-model";

    private readonly Func<int, string, HttpResponseMessage?>? _respond;

    public FakeLlmServer(Func<int, string, HttpResponseMessage?>? respond = null)
    {
        _respond = respond;
    }

    public List<string> Requests { get; } = [];

    /// <summary>
    ///     Сервер принимает запрос и молчит, пока запрос не отменят.
    /// </summary>
    public bool Hang { get; set; }

    /// <summary>
    ///     На каких по счёту запросах (с нуля) сервер принимает запрос и молчит, пока его не отменят.
    /// </summary>
    public Func<int, bool>? HangOn { get; set; }

    /// <summary>
    ///     Ответ модели вызовом инструмента.
    /// </summary>
    public static HttpResponseMessage ToolCallResponse(string functionName, string arguments = "{}")
    {
        var call = new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = "call_1",
            ["type"] = "function",
            ["function"] = new System.Text.Json.Nodes.JsonObject
            {
                ["name"] = functionName,
                ["arguments"] = arguments
            }
        };
        var json = $$"""{"id":"1","object":"chat.completion","created":1,"model":"{{Model}}","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{{call.ToJsonString()}}]},"finish_reason":"tool_calls"}]}""";
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    /// <summary>
    ///     Ответ модели обычным текстом.
    /// </summary>
    public static HttpResponseMessage TextResponse(string text, string finishReason = "stop")
    {
        var content = System.Text.Json.JsonSerializer.Serialize(text);
        var json = $$"""{"id":"1","object":"chat.completion","created":1,"model":"{{Model}}","choices":[{"index":0,"message":{"role":"assistant","content":{{content}}},"finish_reason":"{{finishReason}}"}]}""";
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    /// <summary>
    ///     Ошибка в формате OpenAI API.
    /// </summary>
    public static HttpResponseMessage ErrorResponse(HttpStatusCode status, string message)
    {
        var error = new System.Text.Json.Nodes.JsonObject
        {
            ["error"] = new System.Text.Json.Nodes.JsonObject
            {
                ["message"] = message,
                ["type"] = "BadRequestError",
                ["code"] = (int) status
            }
        };
        var json = error.ToJsonString();
        return new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "HttpClient живёт столько же, сколько транспорт клиента")]
    public OpenAIClient CreateClient(TimeSpan? networkTimeout = null, PipelinePolicy? retryPolicy = null)
    {
        return new(
            new ApiKeyCredential("test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("http://llm.test/v1"),
                NetworkTimeout = networkTimeout,
                RetryPolicy = retryPolicy ?? new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(new HttpClient(this))
            });
    }

    public IChatClient CreateChatClient()
    {
        return CreateClient().GetChatClient(Model).AsIChatClient();
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ответ забирает HttpClient")]
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        int index;
        lock (Requests)
        {
            index = Requests.Count;
            Requests.Add(body);
        }

        if (Hang || HangOn?.Invoke(index) == true)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return _respond?.Invoke(index, body) ?? TextResponse("ok");
    }
}

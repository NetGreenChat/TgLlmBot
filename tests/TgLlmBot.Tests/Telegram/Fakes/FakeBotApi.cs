using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Telegram.Bot;

namespace TgLlmBot.Tests.Telegram.Fakes;

/// <summary>
///     Фейковый Bot API в процессе: обработчик HTTP под настоящим <see cref="TelegramBotClient" />.
///     Записывает все запросы и отвечает на них как Telegram.
/// </summary>
internal sealed class FakeBotApi : HttpMessageHandler
{
    public const long BotId = 999;

    public const string BotUsername = "TestBot";

    private const string Token = "999:TEST-TOKEN";

    private readonly ConcurrentBag<HttpClient> _clients = [];
    private readonly ConcurrentQueue<string> _updateBatches = new();
    private int _nextMessageId = 1000;

    public ConcurrentQueue<FakeBotApiCall> Calls { get; } = new();

    /// <summary>
    ///     Подмена ответа: по имени метода и телу запроса - код и JSON ответа, либо <see langword="null" />,
    ///     чтобы ответить как обычно.
    /// </summary>
    public Func<string, JsonObject, (HttpStatusCode Status, string Body)?>? Override { get; set; }

    /// <summary>
    ///     Ответ на <c>getChatMember</c>: по чату и пользователю - JSON объекта ChatMember.
    /// </summary>
    public Func<long, long, string> ChatMember { get; set; } = static (_, userId) =>
        $$$"""{"status":"member","user":{"id":{{{userId}}},"is_bot":false,"first_name":"U{{{userId}}}"}}""";

    /// <summary>
    ///     Сколько «висит» long polling, когда апдейтов нет.
    /// </summary>
    public TimeSpan EmptyPollDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    public TelegramBotClient CreateClient()
    {
        var httpClient = new HttpClient(this, false);
        _clients.Add(httpClient);
        return new(Token, httpClient);
    }

    public void EnqueueUpdates(params string[] updates)
    {
        _updateBatches.Enqueue("[" + string.Join(",", updates) + "]");
    }

    public FakeBotApiCall[] CallsOf(string method)
    {
        return Calls.Where(x => x.Method == method).ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var method = request.RequestUri!.Segments[^1];
        var body = await ReadBodyAsync(request.Content, cancellationToken);
        Calls.Enqueue(new(DateTimeOffset.UtcNow, method, body));

        if (Override?.Invoke(method, body) is { } overridden)
        {
            return Json(overridden.Status, overridden.Body);
        }

        switch (method)
        {
            case "getUpdates":
                if (_updateBatches.TryDequeue(out var batch))
                {
                    return Ok(batch);
                }

                await Task.Delay(EmptyPollDelay, cancellationToken);
                return Ok("[]");
            case "getMe":
                return Ok(BotUserJson());
            case "getChatMember":
                return Ok(ChatMember(GetLong(body, "chat_id"), GetLong(body, "user_id")));
            case "sendMessage":
            case "sendPhoto":
                return Ok(SentMessageJson(method, body));
            default:
                return Ok("true");
        }
    }

    private static async Task<JsonObject> ReadBodyAsync(HttpContent? content, CancellationToken cancellationToken)
    {
        switch (content)
        {
            case null:
                return new();
            case MultipartFormDataContent multipart:
                {
                    // Файлы (sendPhoto) Telegram.Bot шлёт формой: в тело попадают только текстовые поля
                    var result = new JsonObject();
                    foreach (var part in multipart)
                    {
                        var disposition = part.Headers.ContentDisposition;
                        var name = disposition?.Name?.Trim('"');
                        if (name is null || disposition!.FileName is not null || disposition.FileNameStar is not null)
                        {
                            continue;
                        }

                        result[name] = await part.ReadAsStringAsync(cancellationToken);
                    }

                    return result;
                }
            default:
                {
                    var text = await content.ReadAsStringAsync(cancellationToken);
                    return string.IsNullOrWhiteSpace(text) ? new() : JsonNode.Parse(text)?.AsObject() ?? new JsonObject();
                }
        }
    }

    private string SentMessageJson(string method, JsonObject body)
    {
        var chatId = GetLong(body, "chat_id");
        var message = new JsonObject
        {
            ["message_id"] = Interlocked.Increment(ref _nextMessageId),
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = chatId > 0 ? "private" : "supergroup" },
            ["from"] = JsonNode.Parse(BotUserJson())
        };
        if (method == "sendPhoto")
        {
            message["photo"] = new JsonArray(new JsonObject { ["file_id"] = "photo", ["file_unique_id"] = "photo-u", ["width"] = 10, ["height"] = 10 });
            if (GetString(body, "caption") is { } caption)
            {
                message["caption"] = caption;
            }
        }
        else
        {
            message["text"] = GetString(body, "text");
        }

        return message.ToJsonString();
    }

    private static string BotUserJson()
    {
        return $$"""{"id":{{BotId}},"is_bot":true,"first_name":"Bot","username":"{{BotUsername}}"}""";
    }

    public static long GetLong(JsonObject body, string name)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body[name] switch
        {
            JsonValue value when value.TryGetValue<long>(out var number) => number,
            JsonValue value when value.TryGetValue<string>(out var text) => long.Parse(text, CultureInfo.InvariantCulture),
            _ => 0
        };
    }

    public static string? GetString(JsonObject body, string name)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    private static HttpResponseMessage Ok(string resultJson)
    {
        return Json(HttpStatusCode.OK, "{\"ok\":true,\"result\":" + resultJson + "}");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
    {
        return new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}

internal sealed record FakeBotApiCall(DateTimeOffset At, string Method, JsonObject Body);

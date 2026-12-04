using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Telegram.Bot;

namespace TgLlmBot.Tests.Llm.Fakes;

/// <summary>
///     Bot API в памяти: запоминает вызовы и по желанию отвечает ошибкой.
/// </summary>
internal sealed class FakeTelegramApi : HttpMessageHandler
{
    public const long BotId = 123456789;

    private int _nextMessageId = 5000;

    public List<TelegramCall> Calls { get; } = [];

    /// <summary>
    ///     Текст ошибки для вызова или <see langword="null" />, если вызов успешен.
    /// </summary>
    public Func<TelegramCall, string?>? Fail { get; set; }

    public IEnumerable<TelegramCall> Sent => Calls.Where(static x => x.Error is null);

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "HttpClient живёт столько же, сколько клиент бота")]
    public TelegramBotClient CreateClient()
    {
        return new(new TelegramBotClientOptions("123456789:AAEfakefakefakefakefakefakefakefake1"), new HttpClient(this));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var method = request.RequestUri!.AbsolutePath.Split('/').Last();
        var body = await ReadBodyAsync(request, cancellationToken);
        var call = new TelegramCall(method, body);
        call.Error = Fail?.Invoke(call);
        lock (Calls)
        {
            Calls.Add(call);
        }

        if (call.Error is not null)
        {
            var error = new JsonObject
            {
                ["ok"] = false,
                ["error_code"] = 400,
                ["description"] = call.Error
            };
            return new(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(error.ToJsonString(), Encoding.UTF8, "application/json")
            };
        }

        var isEphemeral = body?["ephemeral_message_parameters"] is not null;
        call.ResultMessageId = isEphemeral ? 0 : Interlocked.Increment(ref _nextMessageId);
        var chatId = long.Parse(body?["chat_id"]?.ToString() ?? "-100", CultureInfo.InvariantCulture);
        var message = new JsonObject
        {
            ["message_id"] = call.ResultMessageId,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["chat"] = new JsonObject
            {
                ["id"] = chatId,
                ["type"] = "supergroup",
                ["title"] = "Test chat"
            },
            ["from"] = new JsonObject
            {
                ["id"] = BotId,
                ["is_bot"] = true,
                ["first_name"] = "Альфа",
                ["username"] = "alpha_test_bot"
            }
        };
        if (isEphemeral)
        {
            var receiverId = long.Parse(body!["ephemeral_message_parameters"]!["receiver_user_id"]!.ToString(), CultureInfo.InvariantCulture);
            message["ephemeral_message_id"] = 7;
            message["receiver_user"] = new JsonObject
            {
                ["id"] = receiverId,
                ["is_bot"] = false,
                ["first_name"] = "Получатель"
            };
        }

        if (call.ReplyToMessageId is { } replyTo)
        {
            message["reply_to_message"] = new JsonObject
            {
                ["message_id"] = replyTo,
                ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["chat"] = new JsonObject
                {
                    ["id"] = chatId,
                    ["type"] = "supergroup"
                }
            };
        }

        if (method == "sendPhoto")
        {
            message["caption"] = call.Text;
            message["photo"] = new JsonArray(new JsonObject
            {
                ["file_id"] = "x",
                ["file_unique_id"] = "y",
                ["width"] = 1,
                ["height"] = 1
            });
        }
        else
        {
            message["text"] = call.Text;
        }

        var ok = new JsonObject
        {
            ["ok"] = true,
            ["result"] = message
        };
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(ok.ToJsonString(), Encoding.UTF8, "application/json")
        };
    }

    private static async Task<JsonNode?> ReadBodyAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is null)
        {
            return null;
        }

        var mediaType = request.Content.Headers.ContentType?.MediaType;
        if (mediaType == "application/json")
        {
            return JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        if (request.Content is MultipartFormDataContent multipart)
        {
            var result = new JsonObject();
            foreach (var part in multipart)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? "?";
                if (part is StringContent stringContent)
                {
                    var value = await stringContent.ReadAsStringAsync(cancellationToken);
                    result[name] = value.Length > 0 && value[0] == '{' ? JsonNode.Parse(value) : value;
                }
                else
                {
                    result[name] = "<binary>";
                }
            }

            return result;
        }

        return null;
    }
}

/// <summary>
///     Вызов Bot API.
/// </summary>
internal sealed class TelegramCall
{
    public TelegramCall(string method, JsonNode? body)
    {
        Method = method;
        Body = body;
    }

    public string Method { get; }

    public JsonNode? Body { get; }

    public string? Text => Body?["text"]?.ToString() ?? Body?["caption"]?.ToString();

    public string? ParseMode => Body?["parse_mode"]?.ToString();

    public int? ReplyToMessageId => Body?["reply_parameters"]?["message_id"]?.GetValue<int>();

    public int? MessageThreadId => Body?["message_thread_id"] is { } node ? int.Parse(node.ToString(), CultureInfo.InvariantCulture) : null;

    public string? Error { get; set; }

    public int ResultMessageId { get; set; }
}

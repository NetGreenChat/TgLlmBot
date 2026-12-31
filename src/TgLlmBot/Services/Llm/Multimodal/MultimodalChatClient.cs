using System;
using System.Buffers;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using TgLlmBot.Services.Media;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;
using OpenAIChatMessage = OpenAI.Chat.ChatMessage;

namespace TgLlmBot.Services.Llm.Multimodal;

/// <summary>
///     Встраивает вложения (<see cref="AttachedMediaContent" />) в тело запроса к LLM.
/// </summary>
/// <remarks>
///     <para>
///         Части <c>image_url</c> и <c>video_url</c> не выражаются средствами Microsoft.Extensions.AI:
///         коннектор OpenAI неизвестные ему контенты выбрасывает молча, а видео не умеет вовсе.
///         Поэтому на каждый раунд запроса (при tool calls их бывает несколько) этот клиент
///         подменяет массив <c>$.messages</c> целиком. Массив подменяется JsonPatch-ем через
///         <see cref="ChatOptions.RawRepresentationFactory" /> - точечный патч по индексу внутри
///         <c>$.messages</c> затирает остальной массив, заменять можно только целиком.
///     </para>
///     <para>
///         Сообщения без вложений сериализует сам OpenAI SDK - тем же преобразованием, что и
///         коннектор Microsoft.Extensions.AI
///         (<see cref="MicrosoftExtensionsAIChatExtensions.AsOpenAIChatMessages" />): системный
///         промпт, вызовы инструментов и их результаты уходят байт в байт так же, как в запросах
///         без вложений. Своими руками собирается только сообщение с вложениями: медиа-части
///         встают ровно туда, где в нём стоят маркеры. Порядок важен: текст перед вложением сервер
///         модели может взять из prefix cache, а всё, что после него, - уже нет.
///     </para>
///     <para>
///         Фабрика вызывающего кода не теряется: сначала вызывается она (патчи
///         <see cref="LlmRawRequestFactory" /> и любые другие), а свои патчи накладываются поверх.
///         Опции вызывающего не меняются - клиент работает с их копией.
///     </para>
///     <para>
///         Клиент обязан стоять в пайплайне ниже <see cref="FunctionInvokingChatClient" />: тот
///         на каждом раунде дополняет список сообщений вызовами инструментов и их результатами,
///         и тело должно собираться из актуального списка, а не из того, с которого начали.
///         Вниз по пайплайну маркеры не идут - их место занимают короткие текстовые заглушки,
///         чтобы логи не тонули в base64 (тело запроса всё равно целиком заменяет патч).
///     </para>
/// </remarks>
public sealed class MultimodalChatClient : DelegatingChatClient
{
    /// <summary>
    ///     Те же правила записи, что у OpenAI SDK: кириллица и base64 (в том числе «+») не экранируются.
    /// </summary>
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false
    };

    /// <summary>
    ///     Формат, в котором OpenAI SDK пишет модели в тело запроса.
    /// </summary>
    private static readonly ModelReaderWriterOptions WireOptions = new("W");

    private readonly bool _disableThinking;

    public MultimodalChatClient(IChatClient innerClient, bool disableThinking)
        : base(innerClient)
    {
        _disableThinking = disableThinking;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var roundMessages = messages.ToList();
        if (!HasAttachedMedia(roundMessages))
        {
            return base.GetResponseAsync(roundMessages, options, cancellationToken);
        }

        // Тело раунда собирается сразу: фабрика вызывается коннектором по одному разу на запрос,
        // и каждый раз должна отдавать именно этот раунд
        var messagesJson = SerializeRoundMessages(roundMessages, options);
        var callerFactory = options?.RawRepresentationFactory;
        var disableThinking = _disableThinking;
        var roundOptions = options?.Clone() ?? new ChatOptions();
        roundOptions.RawRepresentationFactory = client => CreatePatchedOptions(callerFactory, client, messagesJson, disableThinking);
        return base.GetResponseAsync(ReplaceMarkersWithPlaceholders(roundMessages), roundOptions, cancellationToken);
    }

    /// <summary>
    ///     Стриминг с медиа-вложениями не поддерживается: подменить тело запроса по раундам
    ///     стрима нельзя, и молча потерять вложения было бы хуже, чем отказать сразу.
    /// </summary>
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var roundMessages = messages.ToList();
        if (HasAttachedMedia(roundMessages))
        {
            throw new NotSupportedException("Streaming requests with attached media are not supported.");
        }

        return base.GetStreamingResponseAsync(roundMessages, options, cancellationToken);
    }

    private static bool HasAttachedMedia(List<ChatMessage> messages)
    {
        return messages.Any(static message => message.Contents.Any(static content => content is AttachedMediaContent));
    }

    /// <summary>
    ///     Опции запроса от фабрики вызывающего кода с наложенными поверх патчами этого клиента.
    /// </summary>
    private static ChatCompletionOptions CreatePatchedOptions(
        Func<IChatClient, object?>? callerFactory,
        IChatClient client,
        byte[] messagesJson,
        bool disableThinking)
    {
        var options = callerFactory?.Invoke(client) as ChatCompletionOptions ?? new ChatCompletionOptions();
#pragma warning disable SCME0001 // JsonPatch is for evaluation purposes only and is subject to change
        options.Patch.Set("$.messages"u8, messagesJson);
        if (disableThinking)
        {
            // Рассуждения выключены: описание вложения нужно целиком, а не в виде обрубленного
            // по лимиту токенов внутреннего монолога модели
            options.Patch.Set("$.chat_template_kwargs.enable_thinking"u8, false);
        }
#pragma warning restore SCME0001
        return options;
    }

    /// <summary>
    ///     Сообщения раунда в формате провайдера: то же, что сериализовал бы сам коннектор,
    ///     плюс медиа-части <c>image_url</c>/<c>video_url</c> на месте маркеров вложений.
    /// </summary>
    private static byte[] SerializeRoundMessages(List<ChatMessage> messages, ChatOptions? options)
    {
        // Буфер сразу под всё тело: base64 вложений - мегабайты, и перевыделять их по ходу записи накладно
        var estimate = messages.Sum(static message => message.Contents.Sum(static content => content switch
        {
            AttachedMediaContent attached => (long) attached.Media.DataUrl.Length,
            TextContent text => text.Text.Length * 2L,
            _ => 256L
        }));
        var buffer = new ArrayBufferWriter<byte>((int) Math.Min(estimate + 4096, Array.MaxLength));
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartArray();
            // Instructions коннектор превращает в системное сообщение перед остальными - так же и здесь
            var instructions = options?.Instructions;
            if (!string.IsNullOrWhiteSpace(instructions))
            {
                WriteSdkMessage(writer, new SystemChatMessage(instructions));
            }

            foreach (var message in messages)
            {
                var hasMedia = message.Contents.Any(static content => content is AttachedMediaContent);
                foreach (var sdkMessage in new[] { hasMedia ? WithoutMedia(message) : message }.AsOpenAIChatMessages())
                {
                    if (hasMedia)
                    {
                        WriteSdkMessageWithMedia(writer, sdkMessage, message);
                    }
                    else
                    {
                        WriteSdkMessage(writer, sdkMessage);
                    }
                }
            }

            writer.WriteEndArray();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    ///     Сообщение ровно в том виде, в каком его пишет в тело запроса OpenAI SDK.
    /// </summary>
    private static void WriteSdkMessage(Utf8JsonWriter writer, OpenAIChatMessage message)
    {
        var json = ModelReaderWriter.Write(message, WireOptions);
        writer.WriteRawValue(json.ToMemory().Span, skipInputValidation: true);
    }

    /// <summary>
    ///     Сообщение с вложениями: поля - как у SDK, но <c>content</c> - массив, где медиа-части и
    ///     текст идут в том же порядке, что и в исходном сообщении.
    /// </summary>
    private static void WriteSdkMessageWithMedia(Utf8JsonWriter writer, OpenAIChatMessage message, ChatMessage source)
    {
        var json = ModelReaderWriter.Write(message, WireOptions);
        using var document = JsonDocument.Parse(json.ToMemory());
        writer.WriteStartObject();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!property.NameEquals("content"u8))
            {
                property.WriteTo(writer);
            }
        }

        writer.WritePropertyName("content"u8);
        writer.WriteStartArray();
        foreach (var content in source.Contents)
        {
            if (content is AttachedMediaContent attached)
            {
                WriteMediaPart(writer, attached.Media);
            }
            else
            {
                WriteSdkParts(writer, source.Role, content);
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Часть сообщения в том виде, в каком её записал бы SDK. Одиночный текст он отдаёт строкой,
    ///     а не частью массива, - такая строка превращается в текстовую часть.
    /// </summary>
    private static void WriteSdkParts(Utf8JsonWriter writer, ChatRole role, AIContent content)
    {
        foreach (var message in new[] { new ChatMessage(role, [content]) }.AsOpenAIChatMessages())
        {
            var json = ModelReaderWriter.Write(message, WireOptions);
            using var document = JsonDocument.Parse(json.ToMemory());
            if (!document.RootElement.TryGetProperty("content"u8, out var value))
            {
                continue;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    writer.WriteStartObject();
                    writer.WriteString("type"u8, "text"u8);
                    writer.WritePropertyName("text"u8);
                    value.WriteTo(writer);
                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    foreach (var part in value.EnumerateArray())
                    {
                        part.WriteTo(writer);
                    }

                    break;
            }
        }
    }

    /// <summary>
    ///     Медиа-часть сообщения: картинка - <c>image_url</c>, всё движущееся - <c>video_url</c>
    ///     с файлом видео целиком (кадры из него нарежет сервер модели).
    /// </summary>
    private static void WriteMediaPart(Utf8JsonWriter writer, PreparedMedia media)
    {
        writer.WriteStartObject();
        if (media.Kind is PreparedMediaKind.Image)
        {
            writer.WriteString("type"u8, "image_url"u8);
            writer.WriteStartObject("image_url"u8);
        }
        else
        {
            writer.WriteString("type"u8, "video_url"u8);
            writer.WriteStartObject("video_url"u8);
        }

        writer.WriteString("url"u8, media.DataUrl);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Копия сообщения без маркеров вложений - её текст и роль сериализует SDK.
    /// </summary>
    private static ChatMessage WithoutMedia(ChatMessage message)
    {
        var contents = message.Contents
            .Where(static content => content is not AttachedMediaContent)
            .ToList();
        return new(message.Role, contents)
        {
            AuthorName = message.AuthorName,
            MessageId = message.MessageId
        };
    }

    /// <summary>
    ///     Копия сообщений раунда без маркеров: вниз по пайплайну (логирование, коннектор)
    ///     base64 носителей не нужен - тело запроса целиком заменяет патч из фабрики.
    /// </summary>
    private static List<ChatMessage> ReplaceMarkersWithPlaceholders(List<ChatMessage> messages)
    {
        var result = new List<ChatMessage>(messages.Count);
        foreach (var message in messages)
        {
            if (!message.Contents.Any(static content => content is AttachedMediaContent))
            {
                result.Add(message);
                continue;
            }

            var contents = new List<AIContent>(message.Contents.Count);
            foreach (var content in message.Contents)
            {
                if (content is AttachedMediaContent attached)
                {
                    contents.Add(new TextContent($"[медиа-вложение: {DescribePlaceholderKind(attached.Media)}, {attached.Media.PayloadBytes.ToString(CultureInfo.InvariantCulture)} байт]"));
                }
                else
                {
                    contents.Add(content);
                }
            }

            result.Add(new ChatMessage(message.Role, contents));
        }

        return result;
    }

    private static string DescribePlaceholderKind(PreparedMedia media)
    {
        return media.Kind switch
        {
            PreparedMediaKind.Image => "картинка",
            PreparedMediaKind.VideoFile => "видео",
            _ => "вложение"
        };
    }
}

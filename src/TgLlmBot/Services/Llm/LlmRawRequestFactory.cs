using OpenAI.Chat;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Точка расширения тела запроса к LLM.
///     Поля, которых нет в модели OpenAI SDK (например, специфичные для vLLM), дописываются
///     через JsonPatch поверх JSON, сгенерированного SDK.
/// </summary>
public static class LlmRawRequestFactory
{
    /// <summary>
    ///     Создаёт сырые опции запроса для
    ///     <see cref="Microsoft.Extensions.AI.ChatOptions.RawRepresentationFactory" />.
    /// </summary>
    /// <remarks>
    ///     Возвращает НОВЫЙ экземпляр на каждый вызов. Microsoft.Extensions.AI мутирует переданный объект
    ///     (в частности, дописывает в него Tools), а при tool calls запрос уходит несколько раз подряд -
    ///     переиспользование одного экземпляра продублирует список инструментов во втором и последующих запросах.
    ///     Медиа-части запроса дописывает <see cref="Multimodal.MultimodalChatClient" />: когда в сообщениях
    ///     есть вложения, он вызывает эту фабрику и накладывает свои патчи поверх её результата, так что
    ///     патчи отсюда действуют и на запросы с вложениями.
    /// </remarks>
    /// <param name="banCjk">
    ///     Попросить сервер модели не пускать в ответ CJK-токены: <c>"vllm_xargs": {"cjk": "ban"}</c>.
    ///     Понимает это только vLLM с логит-процессором <c>cjk_guard</c>, см. <see cref="CjkText" />.
    /// </param>
    public static ChatCompletionOptions CreateChatCompletionOptions(bool banCjk)
    {
        var options = new ChatCompletionOptions();
        if (banCjk)
        {
#pragma warning disable SCME0001 // JsonPatch is for evaluation purposes only and is subject to change
            options.Patch.Set("$.vllm_xargs.cjk"u8, "ban");
#pragma warning restore SCME0001
        }

        return options;
    }
}

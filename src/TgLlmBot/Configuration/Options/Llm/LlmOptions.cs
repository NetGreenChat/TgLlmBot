using System.ComponentModel.DataAnnotations;
using TgLlmBot.Configuration.Options.Validation;

namespace TgLlmBot.Configuration.Options.Llm;

public class LlmOptions
{
    /// <summary>
    ///     Базовый адрес OpenAI-совместимого API вместе с версией, например <c>http://localhost:1234/v1</c>:
    ///     SDK дописывает к нему только <c>/chat/completions</c>.
    /// </summary>
    [Required]
    [MaxLength(10000)]
    [Url]
    public string Endpoint { get; set; } = default!;

    [Required]
    [MaxLength(10000)]
    [NotPlaceholder]
    public string ApiKey { get; set; } = default!;

    [Required]
    [MaxLength(10000)]
    [NotPlaceholder]
    public string Model { get; set; } = default!;

    [Required]
    [MaxLength(10000)]
    public string DefaultResponse { get; set; } = default!;

    /// <summary>
    ///     Капабилити модели. Не обязательны: без секции модель считается чисто текстовой.
    /// </summary>
    [Required]
    public LlmCapabilitiesOptions Capabilities { get; set; } = new();

    /// <summary>
    ///     LLM платная: у ключа есть расход и лимит в деньгах. Только тогда работает команда
    ///     <c>!usage</c> - статистику ключа она запрашивает у того же хоста, что и LLM
    ///     (<c>GET {Endpoint}/key</c>, как у OpenRouter). По умолчанию выключено.
    /// </summary>
    public bool IsPaid { get; set; }

    /// <summary>
    ///     Сервер модели - vLLM с логит-процессором <c>cjk_guard</c>: бот просит его не пускать
    ///     китайские, японские и корейские токены в ответы, где этих языков никто не просил
    ///     (<c>"vllm_xargs": {"cjk": "ban"}</c>). Против вставок вроде «org chart六大 компаний».
    ///     По умолчанию выключено: другие OpenAI-совместимые API такого поля не знают.
    /// </summary>
    public bool CjkGuard { get; set; }
}

using System;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

/// <summary>
///     Ответ модели, готовый к отправке в чат.
/// </summary>
public sealed class LlmAnswer
{
    public LlmAnswer(string text, int toolCalls)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(toolCalls);
        Text = text;
        ToolCalls = toolCalls;
    }

    /// <summary>
    ///     Текст ответа в Markdown - без отметки о вызовах инструментов.
    /// </summary>
    public string Text { get; }

    /// <summary>
    ///     Сколько вызовов инструментов понадобилось модели: столько и будет в отметке
    ///     (см. <see cref="TgLlmBot.Services.Llm.ToolCallsMark" />).
    /// </summary>
    public int ToolCalls { get; }
}

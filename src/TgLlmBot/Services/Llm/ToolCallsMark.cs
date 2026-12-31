using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Отметка в начале ответа «[🛠️x3]»: готовя его, модель вызывала инструменты, и вызовов было
///     столько. У ответа без вызовов отметки нет.
/// </summary>
/// <remarks>
///     <para>
///         Ставит её бот при отправке, по вызовам, которые сам и выполнил. Модель знает из системного
///         промпта, что отметка значит, но писать её не должна: иначе участники чата видели бы
///         вызовы, которых не было.
///     </para>
///     <para>
///         Что модель видит в своих репликах, то она и пишет дальше, поэтому в истории её прошлые
///         ответы стоят без отметки. В строках реплаев отметка остаётся: там сообщение бота
///         процитировано таким, каким его видят участники, и спросить могут как раз о ней.
///     </para>
/// </remarks>
public static partial class ToolCallsMark
{
    /// <summary>
    ///     Сколько вызовов инструментов стоит за ответом. Вызовы одного раунда считаются по отдельности.
    /// </summary>
    public static int Count(ChatResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        // Результат есть у каждого вызова, который бот выполнил
        return response.Messages.Sum(static message => message.Contents.Count(static content => content is FunctionResultContent));
    }

    /// <summary>
    ///     Отметка для ответа, за которым стоит столько вызовов. Если их не было - пустая строка.
    /// </summary>
    public static string Format(int toolCalls)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(toolCalls);
        return toolCalls is 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"[🛠️x{toolCalls}]");
    }

    /// <summary>
    ///     Текст без отметки, с которой он начинается, - поставленной ботом или написанной моделью.
    /// </summary>
    /// <remarks>
    ///     Бот ставит отметку отдельной строкой, модель могла бы написать её и на одной строке с
    ///     ответом. Но ответ на вопрос, что отметка значит, сам нередко с неё начинается:
    ///     «[🛠️x3] - это…». Такой текст остаётся как есть.
    /// </remarks>
    public static ReadOnlySpan<char> Strip(ReadOnlySpan<char> text)
    {
        var matches = LeadingMarkRegex().EnumerateMatches(text);
        return matches.MoveNext() ? text[matches.Current.Length..] : text;
    }

    [GeneratedRegex(@"\A\[🛠\uFE0F?x\d+\](?:[ \t]*(?:\r?\n|\z)|[ \t]+(?![ \t\p{Ll}\p{Pd}=]))")]
    private static partial Regex LeadingMarkRegex();
}

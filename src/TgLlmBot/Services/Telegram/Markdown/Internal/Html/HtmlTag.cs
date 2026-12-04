using System;
using System.Net;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Html;

/// <summary>
///     Разобранный HTML-тег.
/// </summary>
/// <param name="Name">Имя тега в нижнем регистре, без угловых скобок и слэша: <c>b</c>, <c>br</c>, <c>a</c>.</param>
/// <param name="IsClosing">Закрывающий тег (<c>&lt;/b&gt;</c>).</param>
/// <param name="IsSelfClosing">Тег закрыт сам собой (<c>&lt;br/&gt;</c>).</param>
/// <param name="Attributes">Сырой текст атрибутов.</param>
internal sealed record HtmlTag(string Name, bool IsClosing, bool IsSelfClosing, string Attributes)
{
    /// <summary>
    ///     Значение атрибута (с раскодированными HTML-сущностями) или <see langword="null" />, если атрибута нет.
    /// </summary>
    public string? GetAttribute(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = Attributes;
        var position = 0;
        while (position < text.Length)
        {
            while (position < text.Length && (char.IsWhiteSpace(text[position]) || text[position] == '/'))
            {
                position++;
            }

            var nameStart = position;
            while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('=' or '/'))
            {
                position++;
            }

            if (position == nameStart)
            {
                break;
            }

            var attributeName = text.AsSpan(nameStart, position - nameStart);
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }

            string? value = null;
            if (position < text.Length && text[position] == '=')
            {
                position++;
                while (position < text.Length && char.IsWhiteSpace(text[position]))
                {
                    position++;
                }

                if (position < text.Length && text[position] is '"' or '\'')
                {
                    var quote = text[position];
                    var valueEnd = text.IndexOf(quote, position + 1, StringComparison.Ordinal);
                    if (valueEnd < 0)
                    {
                        valueEnd = text.Length;
                    }

                    value = text[(position + 1)..valueEnd];
                    position = Math.Min(valueEnd + 1, text.Length);
                }
                else
                {
                    var valueStart = position;
                    while (position < text.Length && !char.IsWhiteSpace(text[position]))
                    {
                        position++;
                    }

                    value = text[valueStart..position];
                }
            }

            if (attributeName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(value ?? string.Empty);
            }
        }

        return null;
    }
}

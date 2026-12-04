using System;
using System.Collections.Frozen;
using System.Linq;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Html;

/// <summary>
///     Имена HTML-тегов, которые конвертер понимает и обрабатывает.
/// </summary>
/// <remarks>
///     Тег с любым другим именем - не разметка, а текст: так в ответах LLM выглядят обобщённые типы
///     (<c>Task&lt;T&gt;</c>, <c>List&lt;int&gt;</c>), клавиши (<c>&lt;Enter&gt;</c>) и подстановки (<c>&lt;filename&gt;</c>,
///     <c>&lt;pod-name&gt;</c>). Браузер спрятал бы такой «тег», а вместе с ним и смысл фразы, поэтому он выводится как написан.
///     Теги форм, страниц и встраиваемого содержимого (<c>&lt;input&gt;</c>, <c>&lt;form&gt;</c>, <c>&lt;html&gt;</c>,
///     <c>&lt;script&gt;</c>, <c>&lt;iframe&gt;</c>) в Telegram ничего не значат, а вне блока кода появляются, когда модель
///     рассказывает про HTML, - они тоже остаются текстом.
/// </remarks>
internal static class HtmlTagNames
{
    /// <summary>
    ///     Теги, которые начинают и заканчивают строку: перед ними и после них - перевод строки.
    /// </summary>
    private static readonly string[] BlockLevelTags =
    [
        "address", "article", "aside", "blockquote", "caption", "center", "dd", "details", "div", "dl", "dt", "figcaption", "figure", "footer",
        "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "main", "nav", "ol", "p", "pre", "section", "summary", "table", "tbody", "tfoot",
        "thead", "think", "tr", "ul"
    ];

    /// <summary>
    ///     Теги без содержимого и без закрывающего тега.
    /// </summary>
    private static readonly string[] VoidTags = ["br", "col", "hr", "img", "wbr"];

    /// <summary>
    ///     Остальные понятные теги: форматирование (превращается в сущности Telegram), пункты списков, ячейки таблиц,
    ///     ссылки и обёртки, от которых в Telegram остаётся только текст (<c>&lt;sup&gt;</c>, <c>&lt;mark&gt;</c>, <c>&lt;abbr&gt;</c>).
    /// </summary>
    private static readonly string[] InlineTags =
    [
        "a", "abbr", "b", "bdi", "bdo", "big", "cite", "code", "colgroup", "del", "dfn", "em", "font", "i", "ins", "kbd", "li", "mark", "nobr",
        "q", "rp", "rt", "ruby", "s", "samp", "small", "span", "strike", "strong", "sub", "sup", "td", "tg-spoiler", "th", "tt", "u", "var"
    ];

    private static readonly FrozenSet<string> BlockLevel = BlockLevelTags.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Void = VoidTags.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Known = BlockLevelTags.Concat(VoidTags).Concat(InlineTags).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    ///     Теги, внутри которых не HTML, а сырой текст: код скрипта, стили, содержимое поля ввода.
    /// </summary>
    private static readonly FrozenSet<string> RawText = new[] { "script", "style", "textarea" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    ///     Понимает ли конвертер тег с этим именем (имя в нижнем регистре, как в <see cref="HtmlTag.Name" />).
    /// </summary>
    public static bool IsKnown(string name)
    {
        return Known.Contains(name);
    }

    /// <summary>
    ///     Начинает ли тег новую строку (блочный элемент).
    /// </summary>
    public static bool IsBlockLevel(string name)
    {
        return BlockLevel.Contains(name);
    }

    /// <summary>
    ///     Пустой ли тег: у <c>&lt;br&gt;</c>, <c>&lt;img&gt;</c> и подобных нет ни содержимого, ни закрывающей пары.
    /// </summary>
    public static bool IsVoid(string name)
    {
        return Void.Contains(name);
    }

    /// <summary>
    ///     Сырой ли текст внутри тега (<c>&lt;script&gt;</c>, <c>&lt;style&gt;</c>, <c>&lt;textarea&gt;</c>). Сами эти теги
    ///     конвертер не понимает, но блок, который с них начинается, - это код: он показывается целиком как написан,
    ///     блоком кода, а не разбирается как Markdown.
    /// </summary>
    public static bool IsRawText(string name)
    {
        return RawText.Contains(name);
    }
}

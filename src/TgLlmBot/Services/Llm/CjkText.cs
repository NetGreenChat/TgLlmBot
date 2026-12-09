using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Китайский, японский и корейский (CJK) в запросе к модели.
/// </summary>
/// <remarks>
///     <para>
///         Hy4-flash обучали в основном на китайском, и посреди русского ответа он время от времени
///         вставляет китайское слово вместо русского: «org chart六大 компаний», «под гнётом,每天
///         переворачиваем». Правило в промпте частоту таких вставок снижает, но не убирает. Поэтому бот
///         просит сервер модели запретить CJK-токены на время ответа: vLLM с логит-процессором
///         <c>cjk_guard</c> понимает <c>"vllm_xargs": {"cjk": "ban"}</c>.
///     </para>
///     <para>
///         Сам язык при этом не запрещён: если CJK есть в сообщении, в реплае или в дополнительной
///         просьбе, или участник упоминает эти языки и письменности («переведи на китайский»,
///         «как по-японски», «иероглифы»), запрет не включается.
///     </para>
/// </remarks>
public static partial class CjkText
{
    /// <summary>
    ///     Есть ли в тексте символы CJK: иероглифы, кана, хангыль, бопомофо, китайская и японская
    ///     пунктуация, полноширинные формы.
    /// </summary>
    public static bool Contains(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var rune in text.EnumerateRunes())
        {
            if (IsCjk(rune))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Упоминается ли в тексте китайский, японский или корейский язык, страна или письменность.
    /// </summary>
    public static bool MentionsCjkLanguage(string? text)
    {
        return !string.IsNullOrEmpty(text) && CjkLanguageRegex().IsMatch(text);
    }

    /// <summary>
    ///     Может ли ответу понадобиться CJK: он есть в одном из текстов запроса или о нём там говорят.
    /// </summary>
    public static bool MayBeNeeded(IEnumerable<string?> texts)
    {
        return texts.Any(static text => Contains(text) || MentionsCjkLanguage(text));
    }

    private static bool IsCjk(Rune rune)
    {
        var value = rune.Value;
        return value switch
        {
            >= 0x1100 and <= 0x11FF => true, // Hangul Jamo
            >= 0x2E80 and <= 0x2FDF => true, // CJK radicals, Kangxi radicals
            >= 0x2FF0 and <= 0x2FFF => true, // ideographic description characters
            >= 0x3000 and <= 0x4DBF => true, // CJK punctuation, kana, bopomofo, Hangul jamo, CJK extension A
            >= 0x4E00 and <= 0x9FFF => true, // CJK unified ideographs
            >= 0xA960 and <= 0xA97F => true, // Hangul Jamo extended A
            >= 0xAC00 and <= 0xD7FF => true, // Hangul syllables, Jamo extended B
            >= 0xF900 and <= 0xFAFF => true, // CJK compatibility ideographs
            >= 0xFE30 and <= 0xFE4F => true, // CJK compatibility forms
            >= 0xFF00 and <= 0xFFEF => true, // half-width and full-width forms
            >= 0x20000 and <= 0x3FFFF => true, // CJK extensions B-H
            _ => false
        };
    }

    /// <summary>
    ///     Основы слов про языки, страны и письменности. «Корейка» (мясо) и «мандарин» (фрукт) сюда
    ///     не попадают: нужны «корейск», «коре[яиюе]» и «мандаринск».
    /// </summary>
    [GeneratedRegex(
        @"\b(китай|китаец|японск|япони|японц|корейск|корейц|кореец|коре[яиюе]\b|иероглиф|кандзи|канджи|хираган|катакан|хангыл|хангул|пиньин|путунхуа|кантонск|мандаринск|ханьцз|chinese|china|japanese|japan|korean|korea|kanji|hanzi|hiragana|katakana|hangul|pinyin|mandarin|cantonese)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CjkLanguageRegex();
}

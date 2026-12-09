using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Убирает из текста ответа рассуждения модели, которые сервер модели не отделил от ответа.
/// </summary>
/// <remarks>
///     <para>
///         Рассуждающая модель пишет рассуждения до закрывающего тега <c>&lt;/think&gt;</c>, а парсер
///         рассуждений на сервере переносит их в отдельное поле ответа. Открывающий тег обычно стоит
///         в конце промпта (его подставляет шаблон чата), поэтому в выводе модели от блока рассуждений
///         остаётся только закрывающий тег. У части моделей тег с суффиксом чекпоинта: у Hy4-flash -
///         <c>&lt;/think:opensource&gt;</c>.
///     </para>
///     <para>
///         Парсер справляется не всегда. Hy4-flash часто сразу закрывает блок рассуждений, потом
///         рассуждает уже в тексте ответа и закрывает блок ещё раз. Парсер vLLM делит вывод по
///         первому тегу, и в чат уходят рассуждения вместе со вторым тегом. Бывает и наоборот: модель
///         пишет ответ, закрывает его тегом, будто это были рассуждения, и останавливается или
///         продолжает уже бессвязно; бывает, что посреди ответа открывает новый блок рассуждений.
///         Без парсера на сервере в ответ попадает весь блок <c>&lt;think&gt;...&lt;/think&gt;</c>.
///     </para>
///     <para>
///         Текст делится тегами на куски. Ответ - кусок после последнего закрывающего тега. Если там
///         пусто, ответ - первый кусок, до первого тега: так модель закрыла тегом уже написанный ответ,
///         а дальше если что и писала, то не по делу. Если текст начинается с открывающего тега, первый
///         кусок - рассуждения, и ответа нет. Если текст кончается открытым блоком рассуждений, ответ -
///         кусок перед ним.
///     </para>
///     <para>
///         Теги в коде (в обратных кавычках и в блоках кода) не в счёт: о них может идти речь в самом
///         ответе. По той же причине текст не трогается, если открывающий тег без суффикса стоит не в
///         самом начале: «рассуждения стоят между &lt;think&gt; и &lt;/think&gt;» - разговор о тегах,
///         а не утечка. Тег с суффиксом чекпоинта в обычном тексте не встречается - это всегда утечка.
///     </para>
/// </remarks>
public static partial class LeakedReasoning
{
    /// <summary>
    ///     Текст ответа без утёкших рассуждений либо исходный текст, если утечки нет.
    /// </summary>
    /// <param name="text">Текст ответа модели.</param>
    /// <returns>
    ///     Ответ без рассуждений и тегов. Пустая строка, если ответа модель так и не написала.
    /// </returns>
    public static string Strip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains("think", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var textStart = text.Length - text.AsSpan().TrimStart().Length;
        var tags = new List<ThinkTag>();
        var scanner = new TagScanner(text);
        while (scanner.TryReadNextTag(out var tag))
        {
            if (!tag.IsClosing && !tag.HasSuffix && tag.Start != textStart)
            {
                return text;
            }

            tags.Add(tag);
        }

        if (tags.Count == 0)
        {
            return text;
        }

        var last = tags[^1];
        if (!last.IsClosing)
        {
            // Текст кончается открытым блоком рассуждений: ответ - кусок перед ним
            var segmentStart = tags.Count > 1 ? tags[^2].End : 0;
            return text[segmentStart..last.Start].Trim();
        }

        var afterLast = text[last.End..].TrimStart();
        if (afterLast.Length > 0)
        {
            return afterLast;
        }

        // После последнего тега пусто: ответ - кусок до первого тега. Если текст начинается
        // с открывающего тега, этот кусок пустой - ответа нет
        return text[..tags[0].Start].Trim();
    }

    [GeneratedRegex(@"\G<(/?)think(:[^\s<>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ThinkTagRegex();

    private readonly record struct ThinkTag(int Start, int End, bool IsClosing, bool HasSuffix);

    /// <summary>
    ///     Находит теги рассуждений вне кода Markdown: вне блоков кода (<c>```</c>, <c>~~~</c>)
    ///     и вне кода в обратных кавычках.
    /// </summary>
    private ref struct TagScanner
    {
        private readonly string _text;
        private int _position;
        private bool _atLineStart;
        private char _fenceChar;
        private int _fenceLength;

        public TagScanner(string text)
        {
            _text = text;
            _position = 0;
            _atLineStart = true;
            _fenceChar = '\0';
            _fenceLength = 0;
        }

        public bool TryReadNextTag(out ThinkTag tag)
        {
            while (_position < _text.Length)
            {
                if (_atLineStart && TrySkipFenceLine())
                {
                    continue;
                }

                if (_fenceLength > 0)
                {
                    SkipLine();
                    continue;
                }

                var current = _text[_position];
                if (current == '`')
                {
                    SkipBacktickRun();
                    continue;
                }

                if (current == '<')
                {
                    var match = ThinkTagRegex().Match(_text, _position);
                    if (match.Success)
                    {
                        tag = new(_position, _position + match.Length, match.Groups[1].Length > 0, match.Groups[2].Success);
                        _position += match.Length;
                        _atLineStart = false;
                        return true;
                    }
                }

                _atLineStart = current == '\n';
                _position++;
            }

            tag = default;
            return false;
        }

        /// <summary>
        ///     Строка-ограда блока кода: до трёх пробелов отступа и не меньше трёх <c>`</c> или <c>~</c>.
        ///     Открывает блок, а внутри блока - закрывает его, если это ограда того же вида не короче.
        /// </summary>
        private bool TrySkipFenceLine()
        {
            var index = _position;
            var indent = 0;
            while (index < _text.Length && _text[index] == ' ' && indent < 3)
            {
                index++;
                indent++;
            }

            if (index >= _text.Length || _text[index] is not ('`' or '~'))
            {
                return false;
            }

            var fenceChar = _text[index];
            var runEnd = index;
            while (runEnd < _text.Length && _text[runEnd] == fenceChar)
            {
                runEnd++;
            }

            var runLength = runEnd - index;
            if (runLength < 3)
            {
                return false;
            }

            if (_fenceLength == 0)
            {
                _fenceChar = fenceChar;
                _fenceLength = runLength;
            }
            else if (fenceChar == _fenceChar && runLength >= _fenceLength)
            {
                _fenceLength = 0;
            }

            SkipLine();
            return true;
        }

        private void SkipLine()
        {
            var lineEnd = _text.IndexOf('\n', _position, StringComparison.Ordinal);
            _position = lineEnd < 0 ? _text.Length : lineEnd + 1;
            _atLineStart = true;
        }

        /// <summary>
        ///     Код в обратных кавычках: закрывается такой же по длине серией кавычек в пределах
        ///     абзаца. Серия без пары - просто текст.
        /// </summary>
        private void SkipBacktickRun()
        {
            var runEnd = _position;
            while (runEnd < _text.Length && _text[runEnd] == '`')
            {
                runEnd++;
            }

            var runLength = runEnd - _position;
            var paragraphEnd = _text.IndexOf("\n\n", runEnd, StringComparison.Ordinal);
            var searchEnd = paragraphEnd < 0 ? _text.Length : paragraphEnd;
            var index = runEnd;
            while (index < searchEnd)
            {
                if (_text[index] != '`')
                {
                    index++;
                    continue;
                }

                var closeEnd = index;
                while (closeEnd < _text.Length && _text[closeEnd] == '`')
                {
                    closeEnd++;
                }

                if (closeEnd - index == runLength)
                {
                    _position = closeEnd;
                    _atLineStart = false;
                    return;
                }

                index = closeEnd;
            }

            _position = runEnd;
            _atLineStart = false;
        }
    }
}

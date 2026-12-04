using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Записывает <see cref="FormattedText" /> (целиком или фрагмент) в синтаксисе Telegram MarkdownV2.
/// </summary>
/// <remarks>
///     https://core.telegram.org/bots/api#markdownv2-style
///     <list type="bullet">
///         <item>в тексте экранируются все 18 служебных символов и <c>\</c>, внутри кода - только <c>`</c> и <c>\</c>, в URL - <c>)</c> и <c>\</c>;</item>
///         <item>каждая строка цитаты начинается с <c>&gt;</c>, кроме строк блока кода внутри цитаты: там <c>&gt;</c> стал бы частью кода;</item>
///         <item>
///             соседние маркеры курсива и подчёркивания (<c>_</c> и <c>__</c>) Telegram читает жадно, поэтому между ними
///             вставляется пустая жирная сущность <c>**</c> - так советует документация Bot API; больше нигде разделители не нужны;
///         </item>
///         <item>
///             фрагмент записывается как самостоятельное сообщение: сущности, разрезанные его границами, закрываются в конце
///             и открываются в начале заново, а цитата продолжается с <c>&gt;</c> в начале фрагмента.
///         </item>
///     </list>
///     Заодно считается, сколько сущностей сообщения дойдёт до сервера Telegram: tdlib приводит их к своему виду
///     (fix_entities, split_entities) и отправляет не больше 100, а лишние молча отбрасывает. Ссылки, код и цитаты
///     идут по одной. Жирный, курсив, подчёркивание, зачёркивание и спойлер режутся на куски: по коду (на коде их нет),
///     а там, где начинается кусок другого такого стиля, - каждый уже идущий кусок; соседние куски одного стиля склеиваются.
/// </remarks>
internal static class MarkdownV2Serializer
{
    private static readonly SearchValues<char> TextSpecialCharacters = SearchValues.Create("_*[]()~`>#+-=|{}.!\\");

    /// <summary>
    ///     Записывает сообщение целиком, без пробельных символов по краям.
    /// </summary>
    public static string Serialize(FormattedText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var start = text.SkipLeadingWhitespace(0);
        var end = text.TrimEnd(start, text.Length);
        return Serialize(text, start, end, int.MaxValue, int.MaxValue) ?? string.Empty;
    }

    /// <summary>
    ///     Записывает фрагмент [<paramref name="start" />, <paramref name="end" />) видимого текста как отдельное сообщение.
    /// </summary>
    /// <returns>
    ///     Текст в MarkdownV2 или <see langword="null" />, если он получается длиннее <paramref name="budget" /> или в нём
    ///     больше <paramref name="maxEntities" /> сущностей (в том виде, в каком их отправит tdlib).
    /// </returns>
    public static string? Serialize(FormattedText text, int start, int end, int budget, int maxEntities)
    {
        ArgumentNullException.ThrowIfNull(text);
        var writer = new Writer(text, start, end, budget, maxEntities);
        return writer.Write();
    }

    /// <summary>
    ///     Записывает фрагмент текста без форматирования, только с экранированием.
    /// </summary>
    public static string SerializePlain(string text, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(text);
        var output = new StringBuilder((end - start) * 2);
        for (var i = start; i < end; i++)
        {
            AppendEscaped(output, text[i], false);
        }

        return output.ToString();
    }

    /// <summary>
    ///     Длина фрагмента текста без форматирования после экранирования.
    /// </summary>
    public static int GetPlainLength(ReadOnlySpan<char> text)
    {
        var length = text.Length;
        foreach (var c in text)
        {
            if (TextSpecialCharacters.Contains(c))
            {
                length++;
            }
        }

        return length;
    }

    private static void AppendEscaped(StringBuilder output, char c, bool insideCode)
    {
        if (insideCode ? (c is '`' or '\\') : TextSpecialCharacters.Contains(c))
        {
            output.Append('\\');
        }

        output.Append(c);
    }

    private static string GetOpeningMarker(TelegramEntity entity)
    {
        return entity.Type switch
        {
            TelegramEntityType.Bold => "*",
            TelegramEntityType.Italic => "_",
            TelegramEntityType.Underline => "__",
            TelegramEntityType.Strikethrough => "~",
            TelegramEntityType.Spoiler => "||",
            TelegramEntityType.Code => "`",
            TelegramEntityType.Pre => "```" + entity.Argument + "\n",
            TelegramEntityType.TextLink => "[",
            _ => string.Empty
        };
    }

    private static string GetClosingMarker(TelegramEntity entity)
    {
        return entity.Type switch
        {
            TelegramEntityType.Bold => "*",
            TelegramEntityType.Italic => "_",
            TelegramEntityType.Underline => "__",
            TelegramEntityType.Strikethrough => "~",
            TelegramEntityType.Spoiler => "||",
            TelegramEntityType.Code => "`",
            TelegramEntityType.Pre => "```",
            TelegramEntityType.TextLink => "](" + EscapeUrl(entity.Argument ?? string.Empty) + ")",
            _ => string.Empty
        };
    }

    private static string EscapeUrl(string url)
    {
        var output = new StringBuilder(url.Length + 8);
        foreach (var c in url)
        {
            if (c is ')' or '\\')
            {
                output.Append('\\');
            }

            output.Append(c);
        }

        return output.ToString();
    }

    private sealed class Writer
    {
        private readonly int _budget;
        private readonly int _end;
        private readonly int _maxEntities;
        private readonly List<TelegramEntity> _opening = [];
        private readonly StringBuilder _output;
        private readonly List<(TelegramEntity Entity, int End)> _stack = [];
        private readonly int _start;
        private readonly FormattedText _text;
        private int _entityCount;
        private bool _lastWasUnderscoreMarker;
        private int _splittableMask;

        public Writer(FormattedText text, int start, int end, int budget, int maxEntities)
        {
            _text = text;
            _start = start;
            _end = end;
            _budget = budget;
            _maxEntities = maxEntities;
            _output = new((int) Math.Min((long) budget, ((long) (end - start) * 2) + 64));
        }

        public string? Write()
        {
            var source = _text.Text;
            var entities = _text.Entities;
            var spanning = _text.GetEntitiesSpanning(_start);
            var next = _text.FindFirstEntityStartingAtOrAfter(_start);
            for (var i = _start;; i++)
            {
                var stackChanged = false;
                while (_stack.Count > 0 && _stack[^1].End <= i)
                {
                    AppendMarker(GetClosingMarker(_stack[^1].Entity));
                    _stack.RemoveAt(_stack.Count - 1);
                    stackChanged = true;
                }

                if (i >= _end)
                {
                    break;
                }

                _opening.Clear();
                if (i == _start)
                {
                    foreach (var index in spanning)
                    {
                        _opening.Add(entities[index]);
                    }
                }

                while (next < entities.Count && entities[next].Start == i)
                {
                    _opening.Add(entities[next]);
                    next++;
                }

                if ((i == _start || source[i - 1] == '\n') && NeedsQuotePrefix())
                {
                    _output.Append('>');
                    _lastWasUnderscoreMarker = false;
                }

                foreach (var entity in _opening)
                {
                    AppendMarker(GetOpeningMarker(entity));
                    _stack.Add((entity, Math.Min(entity.End, _end)));
                    stackChanged = true;
                    if (!IsSplittable(entity.Type))
                    {
                        _entityCount++;
                    }
                }

                if (stackChanged)
                {
                    CountSplittablePieces();
                    if (_entityCount > _maxEntities)
                    {
                        return null;
                    }
                }

                AppendEscaped(_output, source[i], IsInsideCode());
                _lastWasUnderscoreMarker = false;
                if (_output.Length > _budget)
                {
                    return null;
                }
            }

            return _output.Length <= _budget ? _output.ToString() : null;
        }

        private static bool IsSplittable(TelegramEntityType type)
        {
            return type is TelegramEntityType.Bold or TelegramEntityType.Italic or TelegramEntityType.Underline or TelegramEntityType.Strikethrough
                or TelegramEntityType.Spoiler;
        }

        /// <summary>
        ///     Считает куски жирного, курсива и прочих разрезаемых стилей так, как их отправит tdlib. Стили, действующие
        ///     на текущем символе (на коде - ни один), сравниваются с действовавшими на предыдущем: стиль, который здесь
        ///     появился, - новый кусок, и если такой есть, каждый продолжающийся стиль тоже начинает здесь новый кусок.
        /// </summary>
        private void CountSplittablePieces()
        {
            var mask = 0;
            foreach (var (entity, _) in _stack)
            {
                if (entity.Type is TelegramEntityType.Code or TelegramEntityType.Pre)
                {
                    mask = 0;
                    break;
                }

                if (IsSplittable(entity.Type))
                {
                    mask |= 1 << (int) entity.Type;
                }
            }

            var started = mask & ~_splittableMask;
            if (started != 0)
            {
                _entityCount += BitOperations.PopCount((uint) started) + BitOperations.PopCount((uint) (mask & _splittableMask));
            }

            _splittableMask = mask;
        }

        private bool NeedsQuotePrefix()
        {
            var quoted = false;
            foreach (var (entity, _) in _stack)
            {
                if (entity.Type is TelegramEntityType.Pre or TelegramEntityType.Code)
                {
                    // Строка внутри кода: '>' стал бы частью кода, а перевод строки внутри кода цитату и так не прерывает
                    return false;
                }

                quoted |= entity.Type == TelegramEntityType.Blockquote;
            }

            foreach (var entity in _opening)
            {
                quoted |= entity.Type == TelegramEntityType.Blockquote;
            }

            return quoted;
        }

        private bool IsInsideCode()
        {
            foreach (var (entity, _) in _stack)
            {
                if (entity.Type is TelegramEntityType.Code or TelegramEntityType.Pre)
                {
                    return true;
                }
            }

            return false;
        }

        private void AppendMarker(string marker)
        {
            if (marker.Length == 0)
            {
                return;
            }

            if (_lastWasUnderscoreMarker && marker[0] == '_')
            {
                // "___" Telegram прочитал бы как подчёркивание + курсив, а не наоборот: разделяем пустым жирным
                _output.Append("**");
            }

            _output.Append(marker);
            _lastWasUnderscoreMarker = marker[^1] == '_';
        }
    }
}

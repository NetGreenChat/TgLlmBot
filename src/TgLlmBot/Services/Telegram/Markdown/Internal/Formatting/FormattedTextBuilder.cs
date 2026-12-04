using System;
using System.Collections.Generic;
using System.Text;

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Собирает <see cref="FormattedText" />: видимый текст, сущности форматирования и места для разрезания.
/// </summary>
/// <remarks>
///     Здесь живут ограничения Telegram, о которых не должен думать рендерер Markdown:
///     <list type="bullet">
///         <item>цитата и блок кода всегда начинаются с новой строки;</item>
///         <item>внутри кода других сущностей не бывает, цитаты не вкладываются в цитаты, ссылки - в ссылки;</item>
///         <item>
///             внутри ссылки и спойлера кода нет: код в ссылке Telegram оставляет вместо ссылки (<c>[`файл`](url)</c> теряет адрес),
///             а спойлер на коде снимает (<c>||`42`||</c> показывает ответ) - такой текст идёт без моноширинного шрифта;
///         </item>
///         <item>одинаковый стиль не вкладывается сам в себя (жирный внутри жирного просто остаётся жирным);</item>
///         <item>
///             сущность, закрытая не по порядку (непарные HTML-теги), закрывается вместе со всеми, что открыты поверх неё,
///             а те сразу открываются заново - вложенность остаётся правильной;
///         </item>
///         <item>пустые сущности отбрасываются, а переводы строк по краям сущности в неё не входят.</item>
///     </list>
///     Переводы строк между блоками и отступы строк пишутся лениво - только когда дальше действительно есть текст,
///     поэтому блок, который ничего не вывел, не оставляет после себя пустых строк.
/// </remarks>
internal sealed class FormattedTextBuilder
{
    private const int NoBreak = int.MaxValue;

    private readonly List<TextBreak> _breaks = [];
    private readonly List<OpenEntity> _open = [];
    private readonly List<ClosedEntity> _closed = [];
    private readonly StringBuilder _text = new();
    private bool _atLineStart = true;
    private int _nextEntityId = 1;
    private int _nextSequence;
    private int _pendingBreakPriority = NoBreak;
    private int _pendingNewLines;
    private bool _skipLeadingSpaces;

    /// <summary>
    ///     Отступ, которым начинается каждая новая строка (кроме строк блока кода).
    /// </summary>
    public string Indent { get; set; } = string.Empty;

    /// <summary>
    ///     Длина уже записанного видимого текста.
    /// </summary>
    public int Length => _text.Length;

    /// <summary>
    ///     Окажется ли следующий символ в начале строки.
    /// </summary>
    public bool IsAtLineStart => _text.Length == 0 || _pendingNewLines > 0 || _atLineStart;

    /// <summary>
    ///     Просит, чтобы следующий текст начался не менее чем после <paramref name="count" /> переводов строки
    ///     (1 - с новой строки, 2 - после пустой строки). В начале сообщения переводы строк не пишутся.
    /// </summary>
    public void RequestNewLines(int count)
    {
        if (count > _pendingNewLines)
        {
            _pendingNewLines = count;
        }
    }

    /// <summary>
    ///     Отмечает, что со следующего текста начинается блок, перед которым удобно разрезать сообщение.
    /// </summary>
    public void RequestBreak(int priority)
    {
        if (priority < _pendingBreakPriority)
        {
            _pendingBreakPriority = priority;
        }
    }

    /// <summary>
    ///     Пропустить пробелы, с которых начнётся следующий текст (например, после чекбокса пункта списка).
    /// </summary>
    public void SkipLeadingSpaces()
    {
        _skipLeadingSpaces = true;
    }

    /// <summary>
    ///     Появился ли непробельный текст после позиции <paramref name="position" />.
    /// </summary>
    public bool HasVisibleTextSince(int position)
    {
        for (var i = position; i < _text.Length; i++)
        {
            if (!char.IsWhiteSpace(_text[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Заканчивается ли уже записанный текст пробелом.
    /// </summary>
    public bool EndsWithSpace => _text.Length > 0 && _text[^1] == ' ';

    /// <summary>
    ///     Дописывает видимый текст.
    /// </summary>
    public void Append(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Append(text.AsSpan());
    }

    /// <summary>
    ///     Дописывает видимый текст.
    /// </summary>
    public void Append(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            Append(c);
        }
    }

    /// <summary>
    ///     Дописывает видимый символ.
    /// </summary>
    public void Append(char c)
    {
        if (c == '\n')
        {
            FlushPending();
            _text.Append('\n');
            _atLineStart = true;
            return;
        }

        if (_skipLeadingSpaces)
        {
            if (c is ' ' or '\t')
            {
                return;
            }

            _skipLeadingSpaces = false;
        }

        FlushPending();
        if (_atLineStart)
        {
            WriteIndent();
        }

        _text.Append(c);
    }

    /// <summary>
    ///     Открывает сущность. Возвращает пустую ссылку, если сущность здесь не нужна или невозможна.
    /// </summary>
    public EntityHandle Open(TelegramEntityType type, string? argument = null)
    {
        var isBlock = type is TelegramEntityType.Pre or TelegramEntityType.Blockquote;
        if (isBlock)
        {
            RequestNewLines(1);
        }

        if (IsOpen(TelegramEntityType.Code) || IsOpen(TelegramEntityType.Pre))
        {
            // Внутри кода Telegram не показывает никакого другого форматирования
            return default;
        }

        if (IsOpen(type))
        {
            // Жирный внутри жирного, цитата внутри цитаты, ссылка внутри ссылки - остаётся внешняя сущность
            return default;
        }

        var isCode = type is TelegramEntityType.Code or TelegramEntityType.Pre;
        if (isCode && (IsOpen(TelegramEntityType.TextLink) || IsOpen(TelegramEntityType.Spoiler)))
        {
            // Код в ссылке или спойлере Telegram не покажет: пропала бы ссылка или открылся бы спойлер
            return default;
        }

        if (isBlock)
        {
            // Строчные сущности не могут продолжаться через границу цитаты или блока кода
            CloseInlineEntities();
        }

        FlushPending();
        if (!isBlock && _atLineStart)
        {
            WriteIndent();
        }

        var entity = new OpenEntity(_nextEntityId++, type, argument, _text.Length, _nextSequence++);
        _open.Add(entity);
        return new(entity.Id);
    }

    /// <summary>
    ///     Закрывает сущность. Если поверх неё открыты другие, они закрываются вместе с ней и сразу открываются заново.
    /// </summary>
    public void Close(EntityHandle handle)
    {
        if (handle.IsNone)
        {
            return;
        }

        var index = _open.Count - 1;
        while (index >= 0 && _open[index].Id != handle.Id)
        {
            index--;
        }

        if (index < 0)
        {
            return;
        }

        var target = _open[index];
        var reopened = _open.GetRange(index + 1, _open.Count - index - 1);
        for (var i = _open.Count - 1; i >= index; i--)
        {
            Finish(_open[i]);
        }

        _open.RemoveRange(index, _open.Count - index);
        foreach (var entity in reopened)
        {
            _open.Add(entity with
            {
                Start = _text.Length,
                Sequence = _nextSequence++
            });
        }

        if (target.Type is TelegramEntityType.Pre or TelegramEntityType.Blockquote)
        {
            RequestNewLines(1);
        }
    }

    /// <summary>
    ///     Завершает сборку: закрывает всё, что осталось открытым.
    /// </summary>
    public FormattedText Build()
    {
        for (var i = _open.Count - 1; i >= 0; i--)
        {
            Finish(_open[i]);
        }

        _open.Clear();
        _closed.Sort(static (left, right) =>
        {
            var byStart = left.Entity.Start.CompareTo(right.Entity.Start);
            if (byStart != 0)
            {
                return byStart;
            }

            var byEnd = right.Entity.End.CompareTo(left.Entity.End);
            return byEnd != 0 ? byEnd : left.Sequence.CompareTo(right.Sequence);
        });
        var entities = new TelegramEntity[_closed.Count];
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i] = _closed[i].Entity;
        }

        return new(_text.ToString(), entities, _breaks.ToArray());
    }

    private bool IsOpen(TelegramEntityType type)
    {
        foreach (var entity in _open)
        {
            if (entity.Type == type)
            {
                return true;
            }
        }

        return false;
    }

    private void CloseInlineEntities()
    {
        for (var i = _open.Count - 1; i >= 0; i--)
        {
            if (_open[i].Type != TelegramEntityType.Blockquote)
            {
                Finish(_open[i]);
                _open.RemoveAt(i);
            }
        }
    }

    private void Finish(OpenEntity entity)
    {
        var start = entity.Start;
        var end = _text.Length;
        while (start < end && _text[start] == '\n')
        {
            start++;
        }

        while (end > start && _text[end - 1] == '\n')
        {
            end--;
        }

        if (end > start)
        {
            _closed.Add(new(new(entity.Type, start, end, entity.Argument), entity.Sequence));
        }
    }

    private void WriteIndent()
    {
        if (Indent.Length > 0 && !IsOpen(TelegramEntityType.Pre))
        {
            _text.Append(Indent);
        }

        _atLineStart = false;
    }

    private void FlushPending()
    {
        if (_pendingNewLines > 0)
        {
            if (_text.Length > 0)
            {
                var existing = 0;
                while (existing < _pendingNewLines && existing < _text.Length && _text[_text.Length - 1 - existing] == '\n')
                {
                    existing++;
                }

                _text.Append('\n', _pendingNewLines - existing);
                _atLineStart = true;
            }

            _pendingNewLines = 0;
        }

        if (_pendingBreakPriority != NoBreak)
        {
            if (_text.Length > 0)
            {
                AddBreak(_text.Length, _pendingBreakPriority);
            }

            _pendingBreakPriority = NoBreak;
        }
    }

    private void AddBreak(int position, int priority)
    {
        if (_breaks.Count > 0 && _breaks[^1].Position == position)
        {
            if (priority < _breaks[^1].Priority)
            {
                _breaks[^1] = new(position, priority);
            }

            return;
        }

        _breaks.Add(new(position, priority));
    }

    private sealed record OpenEntity(int Id, TelegramEntityType Type, string? Argument, int Start, int Sequence);

    private readonly record struct ClosedEntity(TelegramEntity Entity, int Sequence);
}

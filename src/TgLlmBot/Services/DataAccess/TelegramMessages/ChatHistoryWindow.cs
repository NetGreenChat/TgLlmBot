using System;
using System.Collections.Concurrent;
using System.Linq;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Services.DataAccess.TelegramMessages;

/// <summary>
///     Окно истории чата: сколько последних сообщений уезжает в запрос к модели и с какого из них
///     история начинается.
/// </summary>
/// <remarks>
///     <para>
///         Сервер модели не считает заново начало запроса, которое совпало с прошлым (prefix cache).
///         Окно ровно из N последних сообщений сдвигалось бы с каждым новым: менялось бы самое начало
///         истории, и вся она каждый раз считалась бы заново. Поэтому начало окна запоминается и стоит
///         на месте, а новые сообщения только дописываются в конец. Когда окно перерастает максимум,
///         начало переезжает вперёд - сразу до минимума, чтобы следующий переезд случился нескоро.
///     </para>
///     <para>
///         Начало живёт в памяти процесса: после перезапуска окно просто заново начнётся с минимума.
///         У ответов и у описаний вложений оно своё: описатель разбирает сообщения со своей скоростью,
///         иногда возвращается к старым, и общее начало скакало бы между ними туда-сюда.
///     </para>
/// </remarks>
public sealed class ChatHistoryWindow
{
    /// <summary>
    ///     Короче этого окно не бывает, если в чате столько сообщений есть.
    /// </summary>
    public const int MinMessages = 200;

    /// <summary>
    ///     Длиннее этого окно не бывает: дальше его начало переезжает вперёд.
    /// </summary>
    public const int MaxMessages = 300;

    /// <summary>
    ///     То же, что <see cref="MinMessages" />, но в символах. Описания вложений уезжают в контекст
    ///     вместе с сообщениями и точно так же его съедают, поэтому считаются наравне с текстом
    ///     (см. <see cref="MeasureChars" />).
    /// </summary>
    public const int MinChars = 30000;

    /// <summary>
    ///     То же, что <see cref="MaxMessages" />, но в символах.
    /// </summary>
    public const int MaxChars = 45000;

    private readonly ConcurrentDictionary<(long ChatId, ChatHistoryPurpose Purpose), Guid> _starts = new();

    /// <summary>
    ///     Оставляет от последних сообщений чата окно истории.
    /// </summary>
    /// <param name="chatId">Чат.</param>
    /// <param name="purpose">Для какого запроса выбирается история.</param>
    /// <param name="messages">
    ///     Последние сообщения чата в хронологическом порядке - не меньше, чем влезает в максимум окна.
    /// </param>
    public DbChatMessage[] Select(long chatId, ChatHistoryPurpose purpose, DbChatMessage[] messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Length is 0)
        {
            return messages;
        }

        var earliest = FindStart(messages, MaxMessages, MaxChars);
        var latest = FindStart(messages, MinMessages, MinChars);
        var start = _starts.TryGetValue((chatId, purpose), out var startId)
            ? Array.FindIndex(messages, x => x.Id == startId)
            : -1;
        if (start < earliest || start > latest)
        {
            // Начала ещё нет, его удалили вместе со старой историей или окно от него переросло максимум
            start = latest;
            _starts[(chatId, purpose)] = messages[start].Id;
        }

        return messages[start..];
    }

    /// <summary>
    ///     Сколько символов бюджета занимает сообщение: текст, подпись и описания вложений.
    /// </summary>
    public static int MeasureChars(DbChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return (message.Text?.Length ?? 0)
               + (message.Caption?.Length ?? 0)
               + message.Media.Sum(static x => Math.Min(x.ShortDescription?.Length ?? 0, MediaDescriptionLimits.ShortMaxLength));
    }

    /// <summary>
    ///     С какого сообщения начинается самое длинное окно, которое укладывается в ограничения.
    ///     Последнее сообщение входит в окно всегда, даже если бюджет символов превышает оно одно.
    /// </summary>
    private static int FindStart(DbChatMessage[] messages, int maxMessages, int maxChars)
    {
        var start = messages.Length - 1;
        var chars = MeasureChars(messages[start]);
        while (start > 0 && messages.Length - start < maxMessages)
        {
            chars += MeasureChars(messages[start - 1]);
            if (chars > maxChars)
            {
                break;
            }

            start--;
        }

        return start;
    }
}

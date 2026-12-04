using System;
using System.Threading;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Задание на описание вложений одного сообщения чата - для истории.
/// </summary>
/// <remarks>
///     Ответ бота вложений не ждёт: свои вложения он видит в запросе сам. Задание готовит
///     то, что останется в памяти бота, когда сообщение уйдёт в прошлое.
/// </remarks>
public sealed class MediaRecognitionJob
{
    private Action? _onHandled;

    public MediaRecognitionJob(DbChatMessage storedMessage)
    {
        ArgumentNullException.ThrowIfNull(storedMessage);
        StoredMessage = storedMessage;
    }

    public long ChatId => StoredMessage.ChatId;

    public int MessageId => StoredMessage.MessageId;

    /// <summary>
    ///     Идентификатор строки истории. Только по нему можно найти эфемерное сообщение:
    ///     у всех них <see cref="MessageId" /> равен 0.
    /// </summary>
    public Guid StoredMessageId => StoredMessage.Id;

    /// <summary>
    ///     Сохранённая строка истории с коллекцией вложений - источник вложений для описания.
    /// </summary>
    public DbChatMessage StoredMessage { get; }

    /// <summary>
    ///     Задание разобрано - удачно или нет. Очередь, в которую оно было поставлено, снимает
    ///     с сообщения отметку "в очереди", и по нему снова можно ставить задания. Повторный
    ///     вызов ничего не делает.
    /// </summary>
    public void MarkHandled()
    {
        Interlocked.Exchange(ref _onHandled, null)?.Invoke();
    }

    /// <summary>
    ///     Что сделать, когда задание разберут: очередь снимает здесь свою отметку - ту, что
    ///     поставила сама, при постановке именно этого задания.
    /// </summary>
    internal void OnHandled(Action? callback)
    {
        Volatile.Write(ref _onHandled, callback);
    }
}
